from __future__ import annotations

import json
import pickle
import sys
from pathlib import Path

import numpy as np
import pytest
import torch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from extract_open_signs import PlainPickle, label, signedu_clip
from libras_sequence import mirror
from sign_matcher import AVATAR, MOMENTS, STORED, SignEncoder, SignMatcher, as_seen, embed, leading_hand_right, moments, vary
from train_sign_matcher import OTHER_TEXTS, TEXTS, Examples, build, compare, evaluate, metadata_for, person_fold, sign_folds, left_out_folds, train

SIZE = {"width": 16, "size": 8, "layers": 1}


def movement(kind: float, seed: int = 0, count: int = 40) -> np.ndarray:
    """The right hand goes up, to a place that depends on the sign, and comes down."""
    rng = np.random.default_rng(seed)
    path = np.sin(np.linspace(0, np.pi, count))[:, None]
    frames = np.zeros((count, 162), np.float32)
    frames[:, 0], frames[:, 3], frames[:, 7], frames[:, 10] = 0.5, -0.5, -0.7, -0.7
    frames[:, 12:15], frames[:, 36:99] = (0.6, -1.2, 0.0), rng.normal(0, 0.1, 63) + np.tile((0.6, -1.2, 0.0), 21)
    frames[:, 15:18] = np.array([-0.6, -0.5, 0.2]) + path * np.array([np.cos(kind), 1.0, np.sin(kind)])
    fingers = np.stack([np.linspace(0, 0.4, 21), np.linspace(0, 0.1 * kind, 21), np.sin(np.arange(21) * kind) * 0.1], 1)
    frames[:, 99:162] = (frames[:, None, 15:18] + fingers).reshape(count, -1)
    return frames


def corpus() -> Examples:
    clips = [(movement(k), f"S{k}", AVATAR) for k in range(12)]
    clips += [(movement(k, take), f"S{k}", f"MINDS {p:02d}") for k in range(8) for p in range(1, 5) for take in range(2)]
    points = np.stack([moments(f, STORED).reshape(STORED, 54, 3) for f, _, _ in clips])
    return Examples(torch.from_numpy(points), np.array([s for _, s, _ in clips]), np.array([p for *_, p in clips]))


def test_left_handed_signing_becomes_right_handed():
    clip = movement(1)
    assert np.array_equal(leading_hand_right(clip), clip)
    assert np.allclose(leading_hand_right(mirror(clip)), clip)


def test_moments_repeat_or_skip_but_never_blend():
    clip = movement(1, count=9)
    assert all(any(np.array_equal(frame, original) for original in clip) for frame in moments(clip))
    assert np.array_equal(moments(clip)[[0, -1]], clip[[0, -1]])


def test_only_the_avatar_loses_its_resting_hand():
    points = corpus().points[[0, 12]]
    seen = as_seen(points, torch.tensor([True, False]))
    assert seen.shape == (2, MOMENTS, 54, 3)
    assert not seen[0, :, 12:33].any() and seen[1, :, 12:33].any()


def test_variations_change_the_body_and_keep_lost_hands_lost():
    torch.manual_seed(0)
    points = corpus().points[12:20].clone()
    points[:, :, 12:33] = 0
    varied = vary(points, torch.zeros(8, dtype=torch.bool))
    assert not varied[:, :, 12:33].any()
    assert torch.isfinite(varied).all()
    assert (varied[:, :, 5] - points[:, ::2, 5]).abs().mean() > 0.01


def test_a_sign_is_as_close_as_its_closest_example():
    torch.manual_seed(0)
    encoders = [SignEncoder(**SIZE).eval() for _ in range(2)]
    clips = torch.from_numpy(np.stack([moments(movement(k)) for k in range(3)])).float()
    with torch.no_grad():
        examples = embed(encoders, clips.reshape(3, MOMENTS, 54, 3))
        similarity = SignMatcher(encoders, [examples[[2]], examples[[0, 1]]])(clips[[1]])
    assert similarity.shape == (1, 2)
    assert similarity[0, 1] == pytest.approx(1, abs=1e-5)
    assert similarity[0, 0] == pytest.approx(float(examples[1] @ examples[2]), abs=1e-5)


def test_training_never_touches_the_part_left_out():
    data = corpus()
    folds = sign_folds(data)
    out = [i for i, (s, p) in enumerate(zip(data.signs, data.people))
           if p != AVATAR and (folds[s] == 1 or person_fold(p) == 1)]
    assert 0 < len(out) < len(data.signs) - 12
    data.points[out] = float("nan")
    encoder = train(data, 3, 0, fold=1, batch=10, **SIZE)
    assert all(torch.isfinite(p).all() for p in encoder.parameters())


def test_a_larger_test_corpus_does_not_change_what_was_left_out(tmp_path):
    data = corpus()
    for fold in range(4):
        left_out = [str(sign) for sign, f in sign_folds(data).items() if f == fold]
        torch.save({"left_out": left_out}, tmp_path / f"run-{fold}.pt")
    more = Examples(data.points, np.char.replace(data.signs, "S1", "A NEW SIGN"), data.people)
    folds = left_out_folds(more, [str(tmp_path / "run")])
    assert set(folds) == set(more.signs[more.people != AVATAR])
    assert all(folds[sign] == fold for sign, fold in sign_folds(data).items() if sign != "S1")


def test_learns_to_match_people_with_the_avatar(tmp_path):
    data = corpus()
    for fold in range(4):
        encoder = train(data, 60, fold, fold=fold, batch=10, **SIZE)
        left_out = [str(sign) for sign, f in sign_folds(data).items() if f == fold]
        torch.save({"state": encoder.state_dict(), "size": SIZE, "left_out": left_out}, tmp_path / f"run-{fold}.pt")
    runs = [str(tmp_path / "run")]
    found = evaluate(data, runs, draws=1)
    assert {sign for _, sign, *_ in found} == {f"S{k}" for k in range(8)}
    assert np.mean([place < 3 for _, _, place, _, _ in found]) > 0.6  # 3 of 8 by chance
    same = compare(data, runs)
    assert set(same) == {f"S{k}" for k in range(8)}
    matcher, signs = build(data, [encoder], same)
    assert signs == sorted(same)
    assert len(matcher.examples) == 8 * 4 + sum(same.values())  # four people, and the avatar where it moves like them


def test_metadata_refuses_a_sign_without_text():
    assert metadata_for(["A"], {"A": ("Olá.", "Hello.")}, "1")["signs"] == [{"gloss": "A", "pt": "Olá", "en": "Hello"}]
    with pytest.raises(ValueError, match="'B'"):
        metadata_for(["A", "B"], {"A": ("Olá", "Hello")}, "1")


def test_texts_are_written_once():
    known = json.loads(TEXTS.read_text(encoding="utf-8"))
    for file in OTHER_TEXTS:
        assert not set(known) & set(json.loads(file.read_text(encoding="utf-8")))
    portuguese = [text for text, _ in known.values()]
    assert len(set(portuguese)) == len(portuguese) and all(english for _, english in known.values())


@pytest.mark.parametrize(("title", "name"), [
    ("Pagar", "PAGAR"), ("Bom dia", "BOM_DIA"), ("Pix", "PIX"), ("Se cuida!", "SE_CUIDA"),
    ("Em breve", "BREVE"), ("4º (quarto)", "QUARTO_LUGAR"), ("Cartão de débito", "CARTÃO_DE_DÉBITO"),
])
def test_titles_become_the_names_of_the_avatar(title, name):
    from libras_vocabulary import avatar_signs

    assert label(title) == avatar_signs().get(name, name)


def test_downloaded_pickle_cannot_run_code(tmp_path):
    file = tmp_path / "bad.pkl"
    file.write_bytes(pickle.dumps(Path("x")))
    with file.open("rb") as stream, pytest.raises(pickle.UnpicklingError, match="Refused"):
        PlainPickle(stream).load()


def test_signedu_hand_goes_to_the_closest_wrist():
    body = [[0.5, 0.2], [0.4, 0.4], [0.6, 0.4], [0.35, 0.6], [0.65, 0.6], [0.35, 0.8], [0.6, 0.3]]
    hand = [{"x": 0.6 + 0.001 * i, "y": 0.3, "z": 0.0} for i in range(21)]
    clip = signedu_clip({"quadros": [{"corpo": body, "pontos": hand, "proporcao": 1.0}] * 20, "quadros_por_segundo": 15})
    assert clip.shape == (20, 162)
    assert clip[:, 99:].any() and not clip[:, 36:99].any()
    assert clip[0, 15:18] == pytest.approx(clip[0, 99:102], abs=1e-5)
