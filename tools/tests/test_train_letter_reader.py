from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
import pytest
import torch

sys.path[:0] = [str(Path(__file__).resolve().parents[1]), str(Path(__file__).resolve().parent)]

import train_letter_reader
from evaluate_letter_reader import closest, mistakes, numbers_made
from letter_reader import ANSWERS, DIGITS, LETTERS, NONE, spellings
from spelled_clips import NUMBER_OF, TOKENS, Sample, SignFolder, load_letters
from spelled_samples import gather
from spelling_folder import hand_of, write_folder
from test_letter_reader import answers
from train_letter_reader import WORDS, align, cut, pad, read, restore, train, vary

torch.set_num_threads(1)


def test_every_letter_is_found_in_its_frames():
    word = [ANSWERS.index(letter) + 1 for letter in "ANNA"]
    places, likely = align(answers("..AA.NN.N...A."), word)
    assert [frames.tolist() for frames in places] == [[2, 3], [5, 6], [8], [12]]
    assert likely == pytest.approx(np.log(0.9) * 6 / 14 + np.log(0.95) * 8 / 14)
    assert align(answers("..AA.NN.N...A."), word[:2] + word[3:])[1] < likely, "it is not ANA"


def test_reading_without_a_list():
    assert "".join(ANSWERS[answer - 1] for answer in read(answers("..AA.NN.N...A."))) == "ANNA"


def test_examples_of_different_lengths_go_together():
    samples = [Sample(np.ones((count, 21, 3), np.float32), np.ones((count, 3), np.float32), [1] * count) for count in (2, 5)]
    hand, other, lengths, letters = pad(samples)
    assert hand.shape == (2, 5, 21, 3) and other.shape == (2, 5, 3)
    assert lengths.tolist() == [2, 5] and hand[0, 2:].abs().sum() == 0
    assert [len(word) for word in letters] == [2, 5]


def test_varying_a_hand_keeps_what_the_camera_lost():
    torch.manual_seed(0)
    hand = torch.from_numpy(np.stack([hand_of("A")] * 20))[None].repeat(64, 1, 1, 1)
    hand[:, 5:8] = 0
    varied = vary(hand)
    lost = varied.abs().sum((2, 3)) == 0
    assert torch.isfinite(varied).all() and lost[:, 5:8].all()
    assert 0 < lost[:, 8:].float().mean() < 0.05, "in some of the examples it loses a few frames more"
    assert (varied[:, :5] - hand[:, :5]).abs().mean() > 0.01


def test_the_network_is_trained_stored_and_used_to_find_letters(tmp_path, monkeypatch, capsys):
    monkeypatch.setattr(train_letter_reader, "STEPS", 2)
    monkeypatch.setattr(train_letter_reader, "BATCH", 4)
    monkeypatch.setattr(train_letter_reader, "MIX", {"composed": 6, "in_spain": 4, "nothing": 2})
    folder, signs = write_folder(tmp_path), SignFolder(tmp_path / "signs")
    train({"spelling": folder.spelling, "signs": signs, "avatar": folder.avatar, "uece": folder.uece, "words": WORDS,
           "left_out": ["SYNAE"], "everything": False}, tmp_path / "run" / "test.pt", epochs=2)
    assert {path.name for path in (tmp_path / "run").iterdir()} == {"test.pt", "test-2.pt"}
    assert torch.load(tmp_path / "run" / "test.pt", weights_only=True)["left_out"] == ["SYNAE"]
    reader = restore(tmp_path / "run" / "test.pt")
    assert reader.leave.out_features == len(TOKENS)

    monkeypatch.setattr(train_letter_reader, "answers_among", knows_everything)
    cut(reader, folder.spelling, signs, folder.uece)
    abroad, brazil = (load_letters(folder.spelling / f"{name}.npz") for name in ("cut-abroad", "cut-libras"))
    assert {"p1@lex40", "LSFB 0"} <= {person for people in abroad.values() for person in people}
    assert "G" not in abroad, "the G of Spain is another one"
    assert {person.split()[0] for people in brazil.values() for person in people} == {"AVATAR", "UECE"}
    assert "cut-libras" in capsys.readouterr().out


def knows_everything(reader, hand, other, tokens):
    """What a network that reads the hands of spelling_folder.py would answer: nothing for the hands it does not know."""
    known = np.stack([hand_of(ANSWERS[token - 1]) if 0 < token <= len(LETTERS) else np.full((21, 3), 9) for token in tokens])
    far = 4 * np.abs((hand - hand[:, :1])[:, None] - (known - known[:, :1])[None]).sum((2, 3))
    far[:, NONE] = 12
    return np.log(np.exp(-far) / np.exp(-far).sum(1, keepdims=True) + 1e-9)


def test_mistakes_are_letters_wrong_missing_or_too_many():
    assert [mistakes(word, "GABRIEL") for word in ("GABRIEL", "GAPRIEL", "GABRIL", "GAABRIEL", "")] == [0, 1, 1, 1, 7]


def test_the_words_offered_are_the_closest_ones():
    found = answers("GG.A.P.R.I.E.L")
    word, = spellings(found)
    assert word.letters == "GAPRIEL"
    assert closest(found, word, ["ANA", "GABRIELA", "GABRIEL", "RAFAEL"])[0] == "GABRIEL"
    assert NUMBER_OF["G"] == ANSWERS.index("G") + 1


def test_numbers_are_put_together_from_the_digits_of_people_left_out(tmp_path):
    folder = write_folder(tmp_path)
    samples = gather(folder.spelling, SignFolder(folder.signs), folder.avatar, folder.uece, WORDS, np.random.default_rng(0))
    recordings = numbers_made(samples, {"SYNAE", "SIGNBANK"}, 5)
    assert len(recordings) == 5
    assert all(points.shape[1:] == (54, 3) and points.any((1, 2)).all() for points in recordings)
    assert samples.pool.keys() <= set(DIGITS)
    assert {person.split()[0] for people in samples.pool.values() for person in people} == {"SYNAE", "SIGNBANK"}
