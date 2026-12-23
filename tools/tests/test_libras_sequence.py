import json

import numpy as np
import pytest
import torch

from dataset_miner import FEATURES_PER_FRAME
from libras_sequence import (
    HAND_FLOATS, HAND_OFFSETS, Clip, SequenceRecognizer, assert_disjoint_signers, augment, compose,
    greedy_decode, resample_to_fps, score, transition,
)


def clip(gloss="A", signer="s1", value=0.5, length=12):
    return Clip(np.full((length, FEATURES_PER_FRAME), value, np.float32), (gloss,), signer)


def test_resampling_follows_time_not_frame_count():
    frames = np.arange(31, dtype=np.float32)[:, None].repeat(FEATURES_PER_FRAME, 1)
    out = resample_to_fps(frames, np.arange(31) * 1000 / 30)
    assert len(out) == 16
    assert out[-1, 0] == 30
    with pytest.raises(ValueError):
        resample_to_fps(frames, np.zeros(31))


def test_transition_never_invents_a_half_visible_hand():
    before, after = clip(value=1).frames[0], clip(value=2).frames[0].copy()
    hand = slice(HAND_OFFSETS[0], HAND_OFFSETS[0] + HAND_FLOATS)
    after[hand] = 0
    path = transition(before, after, 6)
    assert set(np.unique(path[:, hand])) == {0.0, 1.0}
    assert np.all(np.diff(path[:, 0]) > 0)


def test_compose_keeps_order_repetition_and_single_signer():
    sentence = compose([clip("A"), clip("B"), clip("B")], np.random.default_rng(1))
    assert sentence.glosses == ("A", "B", "B")
    assert len(sentence.frames) > 36
    with pytest.raises(ValueError):
        compose([clip("A"), clip("B", signer="s2")], np.random.default_rng(1))


def test_augmentation_does_not_make_a_missing_hand_visible():
    frames = clip().frames.copy()
    hand = slice(HAND_OFFSETS[1], HAND_OFFSETS[1] + HAND_FLOATS)
    frames[:, hand] = 0
    assert not augment(frames, np.random.default_rng(3))[:, hand].any()


def test_padding_does_not_change_a_short_sentence():
    torch.manual_seed(0)
    model = SequenceRecognizer(5).eval()
    x = torch.randn(1, 20, FEATURES_PER_FRAME)
    padded = torch.cat([x, torch.randn(1, 15, FEATURES_PER_FRAME)], 1)
    with torch.no_grad():
        alone, batched = model(x), model(padded, torch.tensor([20]))[:, :20]
    assert torch.allclose(alone, batched, atol=1e-5)


def test_decoding_separates_repeated_glosses_only_across_blank():
    ids = [1, 1, 0, 1, 2, 2, 0]
    log_probs = np.log(np.eye(3)[ids] * 0.9 + 0.03)
    assert [g for g, _ in greedy_decode(log_probs, ["-", "A", "B"])] == ["A", "A", "B"]
    assert greedy_decode(log_probs, ["-", "A", "B"], minimum=0.99) == []


def test_score_counts_empty_output_as_error():
    result = score([["A", "B"], ["A"]], [["A", "B"], []])
    assert result["exact_sentence_rate"] == 0.5
    assert result["gloss_error_rate"] == pytest.approx(1 / 3)
    assert result["empty_hypotheses"] == 1


def test_signer_leakage_is_rejected():
    assert_disjoint_signers(train=[clip(signer="a")], test=[clip(signer="b")])
    with pytest.raises(ValueError, match="leakage"):
        assert_disjoint_signers(train=[clip(signer="a")], test=[clip(signer="a")])


def test_model_learns_order_of_two_toy_movements():
    """Mechanical check of loss, model and decoder together; says nothing about real Libras."""
    rng = np.random.default_rng(0)
    torch.manual_seed(0)
    base = {}
    for i, gloss in enumerate("AB"):
        frames = np.zeros((10, FEATURES_PER_FRAME), np.float32)
        frames[:, 12 + i] = np.sin(np.linspace(0, 3, 10)) * 2
        base[gloss] = Clip(frames, (gloss,), "s")
    sentences = [compose([base[g] for g in rng.choice(["A", "B"], 2)], rng) for _ in range(48)]
    vocabulary = ["-", "A", "B"]
    model = SequenceRecognizer(3, width=48, dropout=0.0)
    optimizer = torch.optim.AdamW(model.parameters(), 4e-3)
    x = torch.nn.utils.rnn.pad_sequence([torch.from_numpy(s.frames) for s in sentences], batch_first=True)
    lengths = torch.tensor([len(s.frames) for s in sentences])
    targets = torch.tensor([[vocabulary.index(g) for g in s.glosses] for s in sentences])
    for _ in range(60):
        loss = torch.nn.functional.ctc_loss(
            model(x, lengths).transpose(0, 1), targets, lengths, torch.full((48,), 2)
        )
        optimizer.zero_grad()
        loss.backward()
        optimizer.step()
    model.eval()
    with torch.no_grad():
        output = model(x, lengths).numpy()
    guesses = [[g for g, _ in greedy_decode(o[:n], vocabulary)] for o, n in zip(output, lengths)]
    assert score([s.glosses for s in sentences], guesses)["exact_sentence_rate"] > 0.9


def test_extraction_order_covers_every_person_before_repeating():
    from extract_uece_landmarks import by_repetition

    names = [f"r/{s}/{p}/IMG_{i}.mp4" for s in ("1_Sim", "2_Luz") for p in ("P1", "P2") for i in (1, 2)]
    first_half = by_repetition(names)[:4]
    assert len({n.rsplit("/", 1)[0] for n in first_half}) == 4


def test_pseudo_glosses_keep_content_words_in_order():
    from uece_sentences import pseudo_glosses, sentence_from_folder

    assert sentence_from_folder("116_Eu estou sem luz.") == "Eu estou sem luz"
    assert pseudo_glosses("Quero receber no meu e-mail") == ("QUERER", "RECEBER", "EMAIL")
    assert pseudo_glosses("Não, eu não quero") == ("NAO", "NAO", "QUERER")


def test_recordings_are_labelled_with_the_names_of_the_avatar_signs():
    from libras_vocabulary import PRIORITY, avatar_signs, label_glosses

    assert label_glosses("BOM_DIA") == ("BOM_DIA",)
    assert label_glosses("EU") == ("EU",)  # as a sign it counts, although it is dropped inside a sentence
    assert label_glosses("PAGO") == label_glosses("PAGAR") == ("PAGAR",)  # one movement, one sign
    assert label_glosses("Não, eu não paguei") == ("NÃO", "NÃO", "PAGAR")
    assert label_glosses("Você pode me ajudar?") == ("VOCÊ", "PODER", "ME", "AJUDAR")
    assert label_glosses("Não sei") == ("NÃO", "SEI")

    wanted = PRIORITY.read_text(encoding="utf-8").split()
    assert len(set(wanted)) == len(wanted)
    assert all(avatar_signs()[name] == name for name in wanted)


def test_left_handed_recordings_are_mirrored_when_loaded(tmp_path):
    from libras_sequence import mirror
    from train_libras_sequence import load_corpus

    frames = np.random.default_rng(0).normal(size=(20, FEATURES_PER_FRAME)).astype(np.float32)
    np.savez(tmp_path / "a.npz", frames=frames, ends=[10, 20], sentences=["SIM", "BOM_DIA"], signers=["SITE 1", "SITE 2"],
             hands=["right", "left"])
    right, left = load_corpus(tmp_path / "a.npz")
    assert (right.glosses, left.glosses) == (("SIM",), ("BOM_DIA",))
    assert np.array_equal(right.frames, frames[:10]) and np.array_equal(left.frames, mirror(frames[10:]))


def test_conversation_marks_where_each_sentence_ends():
    from libras_sequence import resting
    from train_libras_sequence import conversations

    frames = np.zeros((20, FEATURES_PER_FRAME), np.float32)
    frames[:, 99:162], frames[:, 16] = 0.1, -0.5  # right hand in view, below its elbow
    frames[5:15, 16] = 0.5
    clips = [Clip(frames, (name,), "p1") for name in "ABCD"]
    for stream, sentences, ends in conversations(clips, np.random.default_rng(1), 5):
        assert len(sentences) == len(ends) >= 2
        assert resting(stream)[ends[-1] + 5 :].all()
        assert all(np.any(~resting(stream)[a:b]) for a, b in zip([0, *ends], ends))


def test_body_variation_keeps_missing_hands_and_shoulders():
    from libras_sequence import vary_body

    frames = np.random.default_rng(0).normal(size=(12, FEATURES_PER_FRAME)).astype(np.float32)
    frames[4:, HAND_OFFSETS[0] : HAND_OFFSETS[0] + HAND_FLOATS] = 0
    varied = vary_body(frames, np.random.default_rng(1))
    assert np.array_equal(varied[:, :6], frames[:, :6])
    assert not varied[4:, HAND_OFFSETS[0] : HAND_OFFSETS[0] + HAND_FLOATS].any()
    assert not np.array_equal(varied[:, 99:], frames[:, 99:])


def test_every_sentence_has_a_text_under_its_current_name():
    from export_libras_sequence import SIGN_TEXTS, TEXTS
    from libras_vocabulary import label_glosses

    signs, texts = (json.loads(file.read_text(encoding="utf-8")) for file in (SIGN_TEXTS, TEXTS))
    assert not set(signs) & set(texts)
    assert all(label_glosses(name) == (name,) and len(text) == 2 and all(text) for name, text in signs.items())
    assert all(portuguese and english for portuguese, english in texts.values())
    for label in ("Não sei", "URGÊNCIA", "Religar com urgência", "Eu quero pagar com o Cartão de crédito"):
        assert "_".join(label_glosses(label)) in texts


def test_decoder_splits_two_sentences_without_a_pause():
    from libras_decoder import SentenceDecoder

    decoder = SentenceDecoder([(1, 2), (2,), (3, 3)], entry_penalty=1.0, temperature=1.0)
    best = [0, 1, 1, 2, 0, 3, 0, 3, 0, 2, 0, 1]  # the last "1" starts a sentence that never finishes
    probabilities = np.full((len(best), 4), 0.02)
    probabilities[np.arange(len(best)), best] = 0.94
    found = decoder.decode(np.log(probabilities))
    assert [(f.sentence, f.start, f.end) for f in found] == [(0, 1, 4), (2, 5, 8), (1, 9, 10)]
    assert all(f.confidence > 0.99 for f in found)


def test_decoder_confidence_drops_when_sentences_compete():
    from libras_decoder import SentenceDecoder

    decoder = SentenceDecoder([(1, 2), (1, 3)], entry_penalty=0.0, temperature=1.0)
    clear = np.log([[0.9, 0.04, 0.03, 0.03], [0.02, 0.94, 0.02, 0.02], [0.02, 0.02, 0.94, 0.02]])
    doubtful = np.log([[0.9, 0.04, 0.03, 0.03], [0.02, 0.94, 0.02, 0.02], [0.02, 0.02, 0.5, 0.46]])
    assert decoder.decode(clear)[0].confidence > 0.95
    assert 0.5 < decoder.decode(doubtful)[0].confidence < 0.55


def test_streaming_returns_each_sentence_once_and_in_order():
    from libras_decoder import SentenceDecoder, StreamingTranslator

    best = np.array(([0] * 6 + [1] * 3 + [2] * 3 + [0] * 4 + [3] * 3 + [0] * 5) * 8)
    probabilities = np.full((len(best), 4), 0.02)
    probabilities[np.arange(len(best)), best] = 0.94
    decoder = SentenceDecoder([(1, 2), (3,)], entry_penalty=1.0)
    frames = np.zeros((len(best), 162), np.float32)
    frames[:, 0] = np.arange(len(best))
    network = lambda seen: np.log(probabilities[seen[:, 0].astype(int)])  # noqa: E731
    stream = StreamingTranslator(network, decoder, window=60, pause=0)
    found = [s.sentence for frame in frames for s in stream.push(frame)]
    assert len(stream.frames) <= 60 + stream.CONTEXT + stream.stride
    assert found + [s.sentence for s in stream.finish()] == [0, 1] * 8


def test_lowered_hands_end_the_turn_while_a_longer_sentence_is_still_possible():
    from libras_decoder import SentenceDecoder, StreamingTranslator

    best = np.array([0] * 4 + [1] * 4 + [0] * 20)
    table = np.full((len(best), 3), 0.02)
    table[np.arange(len(best)), best] = 0.96
    frames = np.zeros((len(best), 162), np.float32)
    frames[:, 0] = np.arange(len(best))
    frames[:, 99:162] = 0.1  # right hand in view
    frames[:, 16] = np.where(best == 1, 0.5, -0.5)  # right wrist, above and below an elbow at zero

    def first_answer(pause):
        network = lambda seen: np.log(table[seen[:, 0].astype(int)])  # noqa: E731
        stream = StreamingTranslator(network, SentenceDecoder([(1,), (1, 2)], entry_penalty=1.0), pause=pause)
        return next((i for i, frame in enumerate(frames) if stream.push(frame)), None)

    assert first_answer(pause=0) is None
    assert first_answer(pause=6) == 7 + 6


def right_hand(height, count, seen=True, moves=False):
    """Frames with the right wrist at this height above the elbow and the left arm down, out of view."""
    frames = np.zeros((count, 162), np.float32)
    frames[:, 13] = -0.5
    frames[:, 15] = 0.4 * (np.arange(count) % 2) if moves else 0
    frames[:, 16] = height
    frames[:, 99:162] = 0.1 if seen else 0
    return frames


def test_a_turn_ends_when_the_hands_are_low_or_rest_where_the_camera_sees_them():
    from libras_decoder import SigningTurn

    sign = right_hand(0.5, 30, moves=True)

    def ends(*after):
        turn = SigningTurn(pause=4)
        return [i - len(sign) for i, frame in enumerate(np.concatenate([sign, *after])) if turn.push(frame)]

    assert ends(right_hand(-0.5, 30)) == [3]
    assert ends(right_hand(-0.08, 10), sign) == []  # made low, like "rua"
    assert ends(right_hand(0.4, 10, seen=False), sign) == []  # the camera lost the hand
    assert ends(right_hand(0.4, 30, seen=False)) == [14]
    assert ends(right_hand(0.1, 60)) == [19]  # on a table
    assert ends(right_hand(0.5, 60)) == []  # a sign that is held still
    assert ends(right_hand(0.1, 60, moves=True)) == []


def test_a_sign_that_repeats_its_movement_comes_out_once():
    from libras_decoder import SentenceDecoder, StreamingTranslator

    def network(frames):  # sees the sign each time the hand goes up
        sign = np.where(frames[:, 16] > 0.3, 0.96, 0.02)
        return np.log(np.stack([0.98 - sign, sign, np.full(len(frames), 0.02)], axis=1))

    def read(between, known=((1,),)):
        up = right_hand(0.5, 6)
        frames = np.concatenate([up, between, up, right_hand(-0.5, 10)])
        stream = StreamingTranslator(network, SentenceDecoder(list(known), entry_penalty=1.0))
        return [s.sentence for frame in frames for s in stream.push(frame)]

    assert read(right_hand(0.2, 10)) == [0]
    assert read(right_hand(-0.5, 10)) == [0]  # the hand came down for a moment
    assert read(right_hand(-0.5, 30)) == [0, 0]  # signed again
    assert read(right_hand(0.2, 10), known=[(1, 1)]) == [0]  # a sentence that has it twice


def test_a_left_handed_person_is_read_in_a_mirror():
    from libras_decoder import SentenceDecoder, StreamingTranslator
    from libras_sequence import mirror, raised_hands

    right_handed = np.zeros((40, 162), np.float32)
    right_handed[:, 99:162] = 0.1  # right hand in view, above its elbow and to one side
    right_handed[10:30, 15:17] = (-0.4, 0.5)
    right_handed[:10, 16] = right_handed[30:, 16] = -0.5
    left_handed = mirror(right_handed)
    assert np.array_equal(mirror(left_handed), right_handed)
    assert np.array_equal(raised_hands(left_handed), raised_hands(right_handed)[:, ::-1])

    def network(frames):  # knows the sign only when the right hand does it
        sign = np.where(frames[:, 16] > 0, 0.96, 0.02)
        return np.log(np.stack([0.98 - sign, sign, np.full(len(frames), 0.02)], axis=1))

    for person in (right_handed, left_handed):
        stream = StreamingTranslator(network, SentenceDecoder([(1,)], entry_penalty=1.0))
        assert [s.sentence for frame in person for s in stream.push(frame)] == [0]


def test_rest_clips_have_no_target_and_no_movement():
    from train_libras_sequence import rest_clips

    rng = np.random.default_rng(0)
    clips = [Clip(rng.normal(size=(20, 162)).astype(np.float32), ("A",), "p1")] * 4
    for clip in rest_clips(clips, rng, 3):
        assert clip.glosses == ()
        assert len(clip.frames) >= 30 and np.ptp(clip.frames, axis=0).max() == 0


def test_a_sentence_is_refused_when_its_signs_were_not_the_ones_seen():
    from libras_decoder import SentenceDecoder

    known = [(1, 2), (1, 3)]
    decoder = SentenceDecoder(known, entry_penalty=1.0, weakest_sign=0.2, foreign_sign=0.9)

    def segment(*glosses, sure=0.95):
        probabilities = np.full((3 * len(glosses), 6), 0.002)
        for i, gloss in enumerate(glosses):
            probabilities[3 * i : 3 * i + 2, gloss] = sure
            probabilities[3 * i + 2, 0] = sure
        return np.log(probabilities)

    assert decoder.confidence(segment(1, 2), 0) > 0.9
    assert decoder.confidence(segment(1, 4, 2), 0) == 0  # a sign the sentence does not have
    assert decoder.confidence(segment(1, 4, sure=0.8), 0) == 0  # its last sign was never seen
    assert decoder.confidence(segment(2, 1), 0) == 0  # right signs, wrong order


def test_minds_recordings_become_one_word_sentences():
    from extract_minds_landmarks import label
    from uece_sentences import pseudo_glosses

    assert label("15MacaSinalizador03-2") == ("Maçã", "MINDS 03")
    assert pseudo_glosses(label("04AmericaSinalizador12-1")[0]) == ("AMERICA",)
    with pytest.raises(ValueError):
        label("something else")
