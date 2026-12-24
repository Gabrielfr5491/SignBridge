from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
import pytest

sys.path[:0] = [str(Path(__file__).resolve().parents[1]), str(Path(__file__).resolve().parent)]

from cut_sentence_signs import cut_sentences, load, said_at, spans, tokens_of_signs, write
from sign_clips import SignClips
from sign_movements import movement

QUERER, PAGAR, CONTA = 1, 2, 3
TOKENS = {"QUERER": QUERER, "PAGAR": PAGAR, "CONTA": CONTA}


def reading(tokens: list[int], sure: float = 0.99) -> np.ndarray:
    """What the sentence model would answer: one token per frame, 0 when it is none of them."""
    chances = np.full((len(tokens), 4), (1 - sure) / 3)
    chances[range(len(tokens)), tokens] = sure
    return np.log(chances)


def answers(count: int, *signs: tuple[int, int]) -> np.ndarray:
    """What the splitter would answer for signs with these first and last frames."""
    found = np.zeros((count, 2))
    for first, last in signs:
        found[first : last + 1, 0], found[first, 1] = 0.9, 0.8
    return found


def test_each_sign_is_in_the_middle_of_where_it_is_read():
    middles, sure = said_at(reading([0, 1, 1, 0, 2, 2, 2, 0, 0, 1, 0]), [1, 2, 1])
    assert middles == [1.5, 5.0, 9.0]
    assert sure == pytest.approx(np.log(0.99))


def test_a_sign_that_was_not_read_makes_the_reading_unlikely():
    middles, sure = said_at(reading([0, 1, 1, 0, 0, 0, 3, 0]), [1, 2, 3])
    assert 1.5 < middles[1] < 6
    assert sure < np.log(0.99) - 0.3


def test_the_same_sign_twice_has_a_moment_without_it_in_between():
    middles, _ = said_at(reading([1, 1, 1, 1, 0, 1, 1]), [1, 1])
    assert middles == [1.5, 5.5]


def test_a_sign_lasts_until_it_is_over_or_the_next_one_starts():
    assert spans([6, 14, 25], answers(40, (4, 10), (11, 17), (22, 28)), 2, 35) == [(4, 10), (11, 17), (22, 28)]


def test_an_unclear_start_is_enough_between_two_signs_that_were_read():
    seen = answers(30, (4, 20))
    seen[12, 1] = 0.1
    assert spans([7, 16], seen, 2, 25) == [(4, 11), (12, 20)]


def test_nothing_is_cut_when_no_start_is_seen_between_two_signs():
    assert spans([7, 16], answers(30, (4, 20)), 2, 25) is None


def test_the_signs_of_a_sentence_become_recordings_of_each_one(tmp_path):
    frames = np.concatenate([movement(0.5, 1, 20), movement(1.5, 1, 20)])
    read = reading([0] * 9 + [QUERER, QUERER] + [0] * 18 + [PAGAR, PAGAR] + [0] * 9)
    split = answers(40, (6, 14), (26, 34))
    corpus = [(frames, text, "INFORMANTE 3") for text in ("Quero pagar", "Quero", "Quero sumir")]
    write(cut_sentences(corpus, TOKENS, lambda _: read, lambda _: split), tmp_path)
    clips = SignClips.load(tmp_path, ["sentences"])
    assert list(clips.signs) == ["QUERER", "PAGAR"], "one sign alone, or an unknown one, is not a sentence to cut"
    assert set(clips.people) == {"INFORMANTE 3"}
    assert clips.itself.tolist() == [[6, 14], [26, 34]]
    assert clips.raised.tolist() == [[2, 18], [22, 38]], "a little of the way from and to the signs around it"
    assert np.allclose(clips.frames(1), frames[22:39], atol=1e-3)


def test_the_file_says_which_sentences_have_all_their_signs(tmp_path):
    """Only those can teach where one sign gives way to the next."""
    frames = movement(0.5, 1, 40)
    read = reading([0] * 9 + [QUERER, QUERER] + [0] * 8 + [PAGAR, PAGAR] + [0] * 8 + [CONTA, CONTA] + [0] * 9)
    whole, part = answers(40, (6, 14), (17, 24), (27, 34)), answers(40, (6, 14), (17, 24))
    part[21, 1] = 0.3  # the last sign seems to start here, but it was read long after the hands stopped
    corpus = [(frames, "Quero pagar a conta", "INFORMANTE 3"), (frames, "Quero pagar a conta", "INFORMANTE 4")]
    seen = iter((whole, part))
    write(cut_sentences(corpus, TOKENS, lambda _: read, lambda _: next(seen)), tmp_path)
    whole, part = load(tmp_path)
    assert (whole.text, whole.person, whole.complete) == ("Quero pagar a conta", "INFORMANTE 3", True)
    assert whole.signs == [("QUERER", (6, 14)), ("PAGAR", (17, 24)), ("CONTA", (27, 34))]
    assert (part.person, part.complete, [sign for sign, _ in part.signs]) == ("INFORMANTE 4", False, ["QUERER", "PAGAR"])
    assert part.signs[0] == ("QUERER", (6, 14)), "counted from the start of its own sentence"
    assert np.allclose(part.frames, frames, atol=1e-3)
    clips = SignClips.load(tmp_path, ["sentences"])
    assert list(clips.signs) == [sign for sentence in (whole, part) for sign, _ in sentence.signs]


def test_a_sentence_the_model_does_not_recognise_is_left_out():
    unsure = reading([0] * 9 + [QUERER, QUERER] + [0] * 18 + [PAGAR, PAGAR] + [0] * 9, sure=0.5)
    corpus = [(movement(0.5, 1, 40), "Quero pagar", "INFORMANTE 3")]
    assert list(cut_sentences(corpus, TOKENS, lambda _: unsure, lambda _: answers(40, (6, 14), (26, 34)))) == []


def test_two_signs_on_one_movement_are_left_out():
    """The person made one movement for both words, so it is not a clean example of any of them."""
    read = reading([0] * 9 + [QUERER, QUERER, PAGAR, PAGAR] + [0] * 27)
    seen = answers(40, (6, 20))
    corpus = [(movement(0.5, 1, 40), "Quero pagar", "INFORMANTE 3")]
    assert list(cut_sentences(corpus, TOKENS, lambda _: read, lambda _: seen)) == []


def test_the_model_calls_the_signs_by_the_names_of_today():
    known = [{"gloss": "NÃO HAVER ENERGIA", "glosses": [4, 5, 6]}, {"gloss": "NÃO", "glosses": [4]}]
    assert tokens_of_signs(known) == {"NÃO": 4, "TER": 5, "ENERGIA": 6}
