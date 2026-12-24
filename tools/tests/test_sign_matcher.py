from __future__ import annotations

import json
import sys
from dataclasses import replace
from pathlib import Path

import numpy as np
import onnx
import pytest
import torch

sys.path[:0] = [str(Path(__file__).resolve().parents[1]), str(Path(__file__).resolve().parent)]

from libras_sequence import mirror
from libras_vocabulary import JOINED, avatar_signs, one_name
from sign_clips import SignClips, avatar_movements, libras_signs, pack
from sign_matcher import AVATAR, MOMENTS, SignEncoder, SignMatcher, as_seen, embed, leading_hand_right, moments, vary
from sign_movements import PEOPLE, load, movement, signs_folder, small_splitter
from train_sign_matcher import (
    LISTED, RECORDED, TEXTS, Batches, directions, example_directions, examples_of, fold_of_person,
    fold_of_sentence, fold_of_sign, left_out, look, metadata_for, names_of_signs, restore, save, sources_in, train,
    write_fixture,
)

torch.set_num_threads(1)  # faster for networks this small
SIZE = {"width": 16, "size": 8, "layers": 1, "parts": 2, "part_size": 4}
# Signs of the avatar made below the elbows, where the site takes a hand for a resting one. No camera reads them.
TOO_LOW = frozenset("""
    ABALO AJUSTADO ATO_SEXUAL BARRIGA BOLSO CALÇÃO CAMBOJA&PAÍS CINTURA COSTELA CUEIRO DECAIR DIABÉTICO DIPLOMATA
    DOMÉSTICO EMPREENDER EMPREENDIMENTO FLANCO FÍGADO IMPROVISAR JOELHO OVÁRIO PERNA PINGUIM QUADRIL SEGREGAÇÃO SERVIDOR
    SERVO SOFRIMENTO TORTURADA TORTURAR ULTRASSONOGRAFIA
""".split())
ROOT = Path(__file__).resolve().parents[2]
FIXTURES = ROOT / "tests" / "SignBridge.Tests" / "Fixtures"
RECORDING_LIST = ROOT / "frontend" / "src" / "app" / "recording" / "sign-list.json"


@pytest.fixture(scope="module")
def folder(tmp_path_factory) -> Path:
    return signs_folder(tmp_path_factory.mktemp("signs"))


@pytest.fixture
def clips(folder) -> SignClips:
    return load(folder)


@pytest.fixture(scope="module")
def trained(folder) -> SignEncoder:
    return train(load(folder), 80, batch=12, **SIZE)


def encoders(count: int) -> list[SignEncoder]:
    torch.manual_seed(0)
    return [SignEncoder(**SIZE).eval() for _ in range(count)]


def test_left_handed_signing_becomes_right_handed():
    clip = movement(1)
    assert np.array_equal(leading_hand_right(clip), clip)
    assert np.allclose(leading_hand_right(mirror(clip)), clip)


def test_moments_repeat_or_skip_but_never_blend():
    clip = movement(1, count=9)
    assert all(any(np.array_equal(frame, original) for original in clip) for frame in moments(clip))
    assert np.array_equal(moments(clip)[[0, -1]], clip[[0, -1]])


def test_only_the_avatar_loses_its_resting_hand(clips):
    points = clips.whole(np.array([0, 20]))
    seen = as_seen(points, torch.tensor([True, False]))
    assert seen.shape == (2, MOMENTS, 54, 3)
    assert not seen[0, :, 12:33].any() and seen[1, :, 12:33].any()


def test_variations_change_the_body_and_keep_lost_hands_lost(clips):
    torch.manual_seed(0)
    points = clips.whole(np.arange(12, 20))
    points[:, :, 12:33] = 0
    varied = vary(points, torch.zeros(8, dtype=torch.bool))
    assert not varied[:, :, 12:33].any()
    assert torch.isfinite(varied).all()
    assert (varied[:, :, 5] - points[:, ::2, 5]).abs().mean() > 0.01


def test_half_of_the_similarity_comes_from_the_whole_sign_and_half_from_its_parts(clips):
    [encoder] = encoders(1)
    points = as_seen(clips.whole(np.array([0, 5])), torch.tensor([True, True]))
    with torch.no_grad():
        whole, parts = encoder.whole_and_parts(points)
        both = encoder(points)
    expected = 0.5 * whole[0] @ whole[1] + 0.5 * (parts[0] * parts[1]).sum(-1).mean()
    assert float(both[0] @ both[1]) == pytest.approx(float(expected), abs=1e-5)
    assert both.norm(dim=1).tolist() == pytest.approx([1, 1], abs=1e-5)


def test_a_sign_is_as_close_as_its_closest_example():
    both = encoders(2)
    clips = torch.from_numpy(np.stack([moments(movement(k)) for k in range(3)])).float()
    with torch.no_grad():
        examples = embed(both, clips.reshape(3, MOMENTS, 54, 3))
        similarity, direction = SignMatcher(both, [examples[[2]], examples[[0, 1]]])(clips[[1]])
    assert similarity.shape == (1, 2) and torch.allclose(direction, examples[[1]])
    assert similarity[0, 1] == pytest.approx(1, abs=0.01)  # the examples are kept in 8 bits
    assert similarity[0, 0] == pytest.approx(float(examples[1] @ examples[2]), abs=0.01)


def test_each_sign_is_compared_with_its_own_examples():
    [encoder] = encoders(1)
    points = torch.from_numpy(np.stack([moments(movement(k)) for k in range(3)])).float()
    with torch.no_grad():
        size = encoder(points.reshape(3, MOMENTS, 54, 3)).shape[1]
        examples = [torch.nn.functional.normalize(torch.randn(count, size), dim=1) for count in (2, 1, 3, 1, 2)]
        similarity, direction = SignMatcher([encoder], examples)(points)
    assert torch.allclose(similarity, torch.stack([(direction @ own.T).amax(1) for own in examples], 1), atol=0.01)


def test_a_recording_is_cut_around_the_sign(clips):
    index = np.arange(len(clips.signs))
    (low, high), (first, last) = clips.raised.T, clips.itself.T
    assert ((low <= first) & (first < last) & (last <= high)).all()
    for points in (clips.whole(index), clips.tight(index), clips.anywhere(index, np.random.default_rng(0))):
        assert points.shape == (len(index), 64, 54, 3) and torch.isfinite(points).all()
    assert np.array_equal(clips.frames(3)[0], clips.whole(np.array([3]))[0, 0].flatten().numpy())


def test_a_recording_without_a_raised_hand_is_left_out(tmp_path):
    resting = np.repeat(movement(1)[:1], 30, 0)
    resting[:, 15:18], resting[:, 99:162] = (-0.6, -1.2, 0.0), np.tile((-0.6, -1.2, 0.0), 21)
    pack("minds", [(resting, "S1", "MINDS 01"), (movement(1), "S1", "MINDS 01")], small_splitter(), tmp_path)
    assert len(json.loads((tmp_path / "minds.json").read_text(encoding="utf-8"))["clips"]) == 1


def test_half_of_the_signs_and_half_of_the_people_are_left_out(clips):
    for fold in (0, 1):
        out = left_out(clips, fold)
        assert not out[clips.sources == "avatar"].any()
        assert out[clips.sources == "minds"].any() and not out[clips.sources == "minds"].all()
        for sign, person, gone in zip(clips.signs, clips.people, out):
            if person != AVATAR:
                assert gone == (fold_of_sign(sign) == fold or fold_of_person(person) == fold)
    assert fold_of_person("SYNAE 1") is None  # one person made the whole set


def test_what_was_cut_out_of_half_of_the_sentences_is_left_out_too(clips):
    spoken = np.array([f"frase {i % 5}" if source == "minds" else "" for i, source in enumerate(clips.sources)])
    out = left_out(replace(clips, texts=spoken), 0)
    assert out[[fold_of_sentence(text) == 0 for text in spoken]].all()
    assert (out & (spoken == "") == left_out(clips, 0) & (spoken == "")).all()


def test_training_never_touches_the_part_left_out(clips):
    frames = {name: np.array(stream) for name, stream in clips.streams.items()}
    for i in np.flatnonzero(left_out(clips, 1)):
        first, last = clips.raised[i].astype(int)
        frames[clips.sources[i]][first : last + 1] = np.nan
    encoder = train(replace(clips, streams=frames), 3, fold=1, batch=10, **SIZE)
    assert all(torch.isfinite(p).all() for p in encoder.parameters())


def test_a_batch_has_each_sign_once(clips):
    batches = Batches(clips, None, {"signs": {f"S{k}": [f"S{j}" for j in range(12) if j != k] for k in range(12)}},
                      np.random.default_rng(0), size=10)
    for _ in range(20):
        pairs = batches.next()
        assert len({clips.signs[a] for a, _ in pairs}) == len(pairs) == 10
        assert all(clips.signs[a] == clips.signs[b] for a, b in pairs)


def test_learns_which_recordings_are_the_same_sign(clips, trained, tmp_path):
    save(trained, tmp_path / "run.pt", None)
    encoder = restore(tmp_path / "run.pt")
    listed = examples_of(clips, [encoder])
    assert listed.names == sorted(f"S{k}" for k in range(12))
    assert len(listed.sign) == 12 + 8 * (PEOPLE + 1)  # one of each person and of the avatar
    assert (listed.person == "").sum() == 12
    alike = (listed.directions @ listed.directions.T).numpy()
    np.fill_diagonal(alike, -1)
    several = np.isin(listed.sign, np.unique(listed.sign[listed.person != ""]))
    assert (listed.sign[alike.argmax(1)] == listed.sign)[several].mean() > 0.8

    found = look(clips, [encoder])
    assert all(len({clips.signs[i] for i in same}) == 1 for same in found["same"])
    assert {clips.signs[same[0]] for same in found["same"]} == {f"S{k}" for k in range(8)}
    assert all(sign not in others for sign, others in found["signs"].items())


def test_an_example_is_the_same_in_every_export_and_close_to_its_recording(clips, trained):
    both, index = [trained, *encoders(1)], np.arange(len(clips.signs))
    example = example_directions(both, clips, index)
    torch.manual_seed(7)
    assert torch.equal(example, example_directions(both, clips, index))
    of_each_network = example.reshape(len(index), 2, -1).norm(dim=2).numpy()
    assert of_each_network == pytest.approx(0.5**0.5, abs=1e-5)  # they count the same
    closest = (example @ directions(both, clips, index).T).argmax(1).numpy()
    assert (clips.signs[closest] == clips.signs).mean() > 0.9


def test_a_sign_of_the_list_keeps_its_name(tmp_path):
    names = ["ABRIR_MENTE", "Obrigado", "Preciso de ajuda", "ALMOÇAR"]
    np.savez(tmp_path / "contributed.npz", frames=np.zeros((4, 162), np.float32), ends=np.arange(1, 5),
             sentences=np.array(names), signers=np.array(["SITE a"] * 4))
    assert [sign for _, sign, _ in libras_signs(tmp_path / "contributed.npz")] == ["ABRIR_MENTE", "OBRIGADO", "ALMOÇAR"]


def corpus_of(path: Path, names: str, labels: list[str], **more: list[str]) -> Path:
    count = len(labels)
    np.savez(path, frames=np.zeros((count, 162), np.float32), ends=np.arange(1, count + 1),
             **{key: np.array(values) for key, values in ({names: labels} | more).items()})
    return path


def test_recordings_made_before_get_the_names_of_today(tmp_path):
    files = ["QUARTO2", "NOTA2", "NOTÍCIA", "PÁSSARO"]
    signbank = corpus_of(tmp_path / "signbank.npz", "sentences", files, signers=["SIGNBANK 1"] * 4)
    assert [sign for _, sign, _ in libras_signs(signbank)] == ["QUARTO&CÔMODO", "NOTA", "NOTÍCIA", "AVE"]

    avatar = corpus_of(tmp_path / "avatar.npz", "names", ["NOTA", "IRADO", "RAIVA", "a sign it no longer has"])
    assert [sign for _, sign, _ in avatar_movements(avatar)] == ["NOTÍCIA", "RAIVA"]


@pytest.mark.parametrize(("word", "other"), [
    ("RAIVA", "IRADO"), ("NOTÍCIA", "NOTA"), ("ENCONTRAR", "ACHAR"), ("DESISTIR", "DEIXAR"), ("EVACUAR", "MERDA"),
])
def test_a_movement_is_called_by_the_word_people_use_for_it(word, other):
    assert avatar_signs()[word] == avatar_signs()[other] == word


def test_people_of_the_site_are_examples_but_may_know_another_sign_for_the_word(folder, trained, tmp_path):
    for file in folder.iterdir():
        (tmp_path / file.name).write_bytes(file.read_bytes())
    people = [("SITE a", 1), ("SITE b", 1), ("SITE c", 7)]
    pack("contributed", ((movement(kind), "S1", person) for person, kind in people), small_splitter(), tmp_path)
    clips = SignClips.load(tmp_path, sources_in(tmp_path, LISTED + RECORDED))
    listed = examples_of(clips, [trained])
    assert {"SITE a", "SITE b", "SITE c"} <= set(listed.person[listed.sign == listed.names.index("S1")])
    same = [{clips.people[i] for i in group if clips.sources[i] == "contributed"} for group in look(clips, [trained])["same"]]
    assert {"SITE a", "SITE b"} in same
    assert not any("SITE c" in group and len(group) > 1 for group in same)


def test_a_sign_without_a_text_is_never_offered(tmp_path):
    names = names_of_signs()
    rude = next(sign for sign, texts in names.items() if texts == ("", ""))
    pack("avatar", [(movement(k), sign, AVATAR) for k, sign in enumerate((rude, "PIX", "BANCO"))], small_splitter(), tmp_path)
    assert examples_of(SignClips.load(tmp_path, ["avatar"]), encoders(1)).names == ["BANCO", "PIX"]


def test_a_sign_made_in_sentences_is_another_example_of_the_same_person(tmp_path):
    pack("avatar", [(movement(1), "BANCO", AVATAR)], small_splitter(), tmp_path)
    pack("world", [(movement(1, 2), "BANCO", "INFORMANTE 3")], small_splitter(), tmp_path)
    pack("sentences", [(movement(1, seed), "BANCO", person) for seed, person in enumerate(
        ("INFORMANTE 3", "INFORMANTE 3", "INFORMANTE 4"))] + [(movement(2), "SIGN WITHOUT TEXT", "INFORMANTE 4")],
         small_splitter(), tmp_path)
    listed = examples_of(SignClips.load(tmp_path, sources_in(tmp_path, LISTED + RECORDED)), encoders(1))
    assert list(zip(listed.person, listed.in_sentences)) == [
        ("", False), ("INFORMANTE 3", False), ("INFORMANTE 3", True), ("INFORMANTE 4", True)]
    assert listed.names == ["BANCO"]
    assert listed.people() == {"BANCO": 1}, "INFORMANTE 4 only made it in a sentence"


def test_metadata_refuses_a_sign_nobody_wrote():
    texts = {"A": ("olá", "hello"), "B": ("sim", "yes")}
    assert metadata_for(["A", "B"], texts, "1", {"B": 3})["signs"] == [
        {"gloss": "A", "pt": "olá", "en": "hello"}, {"gloss": "B", "pt": "sim", "en": "yes", "people": 3}]
    with pytest.raises(ValueError, match="'B'"):
        metadata_for(["A", "B"], {"A": ("olá", "hello")}, "1")


def test_every_sign_the_camera_reads_has_its_texts():
    names = names_of_signs()
    assert len(names) == len(TEXTS.read_text(encoding="utf-8").splitlines())
    assert {one_name(sign) for sign in avatar_signs().values()} - set(names) == TOO_LOW
    for sign, (portuguese, english) in names.items():
        assert bool(portuguese) == bool(english), sign
        assert portuguese == portuguese.strip() and english == english.strip() and "  " not in portuguese + english, sign


def test_two_signs_never_have_the_same_text():
    texts = [portuguese.lower() for portuguese, _ in names_of_signs().values() if portuguese]
    assert sorted(set(texts)) == sorted(texts)


def test_a_joined_name_stands_for_a_sign_with_texts():
    names, joined = names_of_signs(), json.loads(JOINED.read_text(encoding="utf-8"))
    assert set(joined.values()) <= set(names) and not set(joined) & set(names)


def test_the_published_model_has_the_signs_and_texts_of_the_list():
    published = json.loads(onnx.load(ROOT / "models" / "libras-signs.onnx").metadata_props[0].value)["signs"]
    names = names_of_signs()
    assert {sign["gloss"]: (sign["pt"], sign["en"]) for sign in published} == {
        sign: names[sign] for sign in names if all(names[sign])}


def test_the_recording_page_asks_for_each_movement_the_camera_reads():
    names, rows = names_of_signs(), json.loads(RECORDING_LIST.read_text(encoding="utf-8"))
    movements = {sign for sign in avatar_signs().values() if all(names.get(one_name(sign), ("",)))}
    assert sorted(sign for sign, _ in rows) == sorted(movements)
    assert all(text.lower() == names[one_name(sign)][0].lower() for sign, text in rows)


def test_the_servers_fixture_is_what_this_program_writes(tmp_path):
    write_fixture(tmp_path)
    ours, theirs = (json.loads((folder / "tiny-libras-signs.json").read_text(encoding="utf-8"))
                    for folder in (tmp_path, FIXTURES))
    assert ours["columns"] == theirs["columns"] and ours["frames"] == theirs["frames"]
    for name, values in ours["expected"].items():
        assert values == pytest.approx(theirs["expected"][name], abs=1e-4)
