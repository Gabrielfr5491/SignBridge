from __future__ import annotations

import json
import sys
from pathlib import Path

import numpy as np
import pytest
import torch

sys.path[:0] = [str(Path(__file__).resolve().parents[1]), str(Path(__file__).resolve().parent)]

from letter_reader import ANSWERS, LETTERS, NONE, LetterReader, likelihoods, log_probabilities, other_hand, spellings
from train_letter_reader import WORDS, letters_of, spelled_words, write_fixture

torch.set_num_threads(1)  # faster for networks this small
FIXTURES = Path(__file__).resolve().parents[2] / "tests" / "SignBridge.Tests" / "Fixtures"


def answers(text: str, sure: float = 0.9, second: str = "") -> np.ndarray:
    """What a network would answer: one character per frame, a dot for neither a letter nor a digit.

    ``second`` is what comes after it, far less likely.
    """
    chances = np.full((len(text), 1 + len(ANSWERS)), 0.05 / (len(ANSWERS) - 1))
    for t, made in enumerate(text):
        chances[t, NONE] = 0.95 if made == "." else 0.95 - sure
        if made != ".":
            chances[t, ANSWERS.index(made) + 1] = sure
        if second and second[t] != made:
            chances[t, ANSWERS.index(second[t]) + 1] = sure / 10
    return np.log(chances)


def test_letters_that_come_soon_after_one_another_are_a_word():
    found = spellings(answers("....AA..NN.A...." + "." * 20 + "B.IA" + "."), gap=15, evidence=2)
    assert [(word.letters, word.first, word.last) for word in found] == [("ANA", 4, 11), ("BIA", 36, 39)]


def test_a_letter_made_twice_is_read_twice():
    assert [word.letters for word in spellings(answers("O.TT.TT.O"), evidence=1)] == ["OTTO"]


def test_one_or_two_letters_are_not_a_word():
    assert spellings(answers("..A...B...."), evidence=0) == []
    assert spellings(answers("......"), evidence=0) == []


def test_a_letter_that_looks_like_a_digit_is_still_a_letter():
    seen = answers("L.5.I.8", second="L.U.I.S")
    word, = spellings(seen)
    assert (word.letters, word.first, word.last) == ("LUIS", 0, 6)
    assert word.evidence > 3, "four frames have a letter, whatever the digits say"
    words = ["LAIS", "LUIS", "LUIZ"]
    assert words[int(likelihoods(seen, words).argmax())] == "LUIS"


def test_a_number_is_not_a_word():
    assert spellings(answers("9.0.8.5.1", second="M.O.S.U.I")) == []
    assert spellings(answers("9.0.8.5.1.4.A", second="M.O.S.U.I.L.A")) == [], "one letter does not make it a word"


def test_a_long_word_that_looks_like_a_number_can_be_compared():
    seen = answers("5" * 60 + "." + "8" * 60, sure=0.94, second="U" * 60 + "." + "S" * 60)
    seen[:, 1 : 1 + len(LETTERS)] -= 12  # the letters are almost impossible
    assert likelihoods(seen, ["US", "LAR"]).tolist() == [1, pytest.approx(0, abs=1e-3)]


def test_letters_the_network_doubts_are_not_a_word():
    weak = answers("A.N.A", sure=0.2)
    assert spellings(weak, quiet=2.0, evidence=2.0) == []
    assert spellings(weak, quiet=2.0, evidence=0.5)[0].letters == "ANA"


def test_the_closest_word_forgives_a_wrong_and_a_missing_letter():
    words = ["GABRIEL", "RAFAEL", "GABRIELA", "GILBERTO"]
    assert words[int(likelihoods(answers("GG.A.B.R.I.E.L"), words).argmax())] == "GABRIEL"
    assert words[int(likelihoods(answers("G.A.P.R.I.E.L"), words).argmax())] == "GABRIEL"
    assert words[int(likelihoods(answers("G.A.R.I.E.L.A"), words).argmax())] == "GABRIELA"


def test_likelihoods_are_those_of_ctc():
    rng = np.random.default_rng(0)
    scores = torch.from_numpy(rng.normal(size=(14, 1 + len(ANSWERS)))).log_softmax(-1)
    words = ["ANA", "OTTO", "BIA", "AA"]
    expected = [-torch.nn.functional.ctc_loss(
        scores[:, None], torch.tensor([[LETTERS.index(c) + 1 for c in word]]), [14], [len(word)], reduction="sum").item()
        for word in words]
    found = likelihoods(scores.numpy(), words, quiet=0)
    assert np.allclose(found, np.exp(np.array(expected) - max(expected)))


def test_a_word_longer_than_the_recording_is_impossible():
    assert likelihoods(answers("ANA"), ["ANA", "ANTONIO"]).tolist() == [1, 0]


def test_the_other_hand_is_where_it_is_and_how_fast_it_goes():
    points = torch.zeros(1, 3, 54, 3)
    points[0, 1:, 12:33, 1] = -0.8
    points[0, 2, 12:33, 0] = 0.1
    seen, height, speed = other_hand(points)[0].unbind(1)
    assert seen.tolist() == [0, 1, 1]
    assert height.tolist() == pytest.approx([-1.5, -0.8, -0.8])
    assert speed.tolist() == pytest.approx([0, 0, 0.5])


def test_the_network_reads_recordings_of_any_length():
    reader = LetterReader(width=16, layers=1).eval()
    for frames in (1, 7, 60):
        found = log_probabilities(reader, np.random.default_rng(frames).normal(size=(frames, 162)))
        assert found.shape == (frames, 1 + len(ANSWERS))
        assert np.allclose(np.exp(found).sum(1), 1, atol=1e-5)
    assert np.isfinite(log_probabilities(reader, np.zeros((9, 162)))).all(), "nobody in front of the camera"


def test_the_list_of_words_can_be_spelled():
    words = spelled_words(WORDS)
    assert {"Gabriel", "José", "Conceição", "São Paulo", "CPF", "conta"} <= set(words)
    spelled = [letters_of(word) for word in words]
    assert len(set(spelled)) == len(spelled), "two words with the same letters cannot be told apart"
    assert all(len(word) >= 3 and set(word) <= set(LETTERS) for word in spelled)


def test_the_server_is_tested_with_what_python_answers(tmp_path):
    write_fixture(tmp_path)
    new, stored = (json.loads((folder / "tiny-libras-letters.json").read_text(encoding="utf-8")) for folder in (tmp_path, FIXTURES))
    assert np.allclose(new["frames"], stored["frames"], atol=1e-3)
    assert np.allclose(new["expected"], stored["expected"], atol=1e-3)
