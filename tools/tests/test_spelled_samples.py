from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
import pytest

sys.path[:0] = [str(Path(__file__).resolve().parents[1]), str(Path(__file__).resolve().parent)]

from letter_reader import ANSWERS, DIGITS, LETTERS
from spelled_clips import NUMBER_OF, Sample, SignFolder, bones
from spelled_samples import Samples, Texts, batches, gather, readable, resized, size_of
from spelling_folder import hand_of, spelling, write_folder
from train_letter_reader import MIX, WORDS


@pytest.fixture(scope="module")
def folder(tmp_path_factory):
    return write_folder(tmp_path_factory.mktemp("spelling"))


def samples_of(folder, seed: int = 0, **options) -> Samples:
    return gather(folder.spelling, SignFolder(folder.signs), folder.avatar, folder.uece, WORDS,
                  np.random.default_rng(seed), **options)


@pytest.fixture()
def samples(folder) -> Samples:
    return samples_of(folder)


def everybody(samples: Samples) -> set[str]:
    """Whoever is in some example."""
    return ({person for people in samples.pool.values() for person in people} | set(samples.people) | set(samples.sizes)
            | {word.person for word in (*samples.words, *samples.numbers)} | set(samples.signs_of)
            | {samples.spain.people[word] for word in samples.spanish_words}
            | {samples.belgium.person(word) for word in samples.belgian_words})


def test_the_list_of_the_site_says_what_is_spelled():
    texts = Texts.of(WORDS, ["CASA", "BOM_DIA", "OI"])
    assert {"GABRIEL", "MARIA"} <= set(texts.first_names) and "SILVA" in texts.surnames and "CPF" in texts.others
    assert texts.signs == ["CASA"], "one word of three letters or more"
    letters, weights = texts.next_letters()["Q"]
    assert letters[int(weights.argmax())] == "U"


def test_every_letter_and_digit_has_somebody_who_made_it(samples):
    assert set(ANSWERS) <= set(samples.pool)


def test_who_is_left_out_is_in_no_example(folder):
    """Somebody who only signs in the examples would be known as a person who never spells."""
    with_them = everybody(samples_of(folder))
    assert {"SYNAE", "UECE 4", "MINDS 0"} <= with_them
    assert not {"p3@lex40", "LSFB 2"} & with_them, "kept for tests"
    assert {"p3@lex40", "LSFB 2"} <= everybody(samples_of(folder, everything=True))

    without = samples_of(folder, left_out=["SYNAE", "SIGNBANK", "MINDS 0", "UECE 4"])
    assert everybody(without) == {person for person in with_them
                                  if person not in ("SYNAE", "MINDS 0", "UECE 4") and not person.startswith("SIGNBANK")}
    assert (len(without.sentences), len(without.dates)) == (4, 4), "one of each by the four other people"
    assert not [person for person in samples_of(folder, left_out=["MINDS"]).signs_of if person.startswith("MINDS")]


def test_what_the_dictionary_makes_as_a_quick_sign_is_not_taught_as_spelling(samples):
    assert not [word for word in samples.words if word.person.startswith("SIGNBANK")]
    assert len(samples.signs_of["SIGNBANK"]) == 3, "nor as a sign without letters"


@pytest.mark.parametrize("kind", MIX)
def test_an_example_of_each_kind_can_be_learned(samples, kind):
    for _ in range(30):
        hand, other, letters = getattr(samples, kind)()
        assert hand.shape[1:] == (21, 3) and other.shape == (len(hand), 3) and len(hand) > 0
        assert np.isfinite(hand).all() and np.isfinite(other).all()
        assert readable(Sample(hand, other, letters))
        assert bool(letters) or kind in ("nothing", "sentence")
        if kind == "number":
            assert {ANSWERS[letter - 1] for letter in letters} <= set(DIGITS)


def test_a_word_put_together_has_the_hands_of_its_letters(samples):
    hand, _, letters = samples.composed("BIA", "SYNAE", alone=True)
    assert letters == [NUMBER_OF[letter] for letter in "BIA"]
    directions = bones(hand)[0]
    closest = []
    for letter in "BIA":
        wanted = bones(hand_of(letter)[None])[0]
        closest.append(int((directions * wanted).sum((1, 2)).argmax()))
    assert closest == sorted(closest), "one after the other"
    assert np.allclose(bones(hand)[1], samples.sizes["SYNAE"], atol=1e-4), "a single hand"


def test_who_only_signs_spells_too(samples):
    """The hand and the signs around the word are of the same person."""
    samples.signers_spell = 1.0
    samples.signs_of = {person: signs for person, signs in samples.signs_of.items() if person == "MINDS 1"}
    samples.signs = [samples.signs_of["MINDS 1"]]
    asked = []
    sign = samples.sign
    samples.sign = lambda most=None, person=None: asked.append(person) or sign(most, person)
    for _ in range(10):
        samples.composed("ANA")
    assert set(asked) == {"MINDS 1"}


def test_speeds_are_letters_per_second(samples):
    lasts = {}
    for speed in (2.0, 5.0):
        samples.speeds = (speed, speed)
        lasts[speed] = np.mean([len(samples.composed("GABRIELA", alone=True).hand) / 15 for _ in range(30)])
    assert lasts[2.0] == pytest.approx(4, rel=0.25) and lasts[5.0] == pytest.approx(1.6, rel=0.3)


def test_a_movement_in_another_hand():
    hand = spelling("ANA")[:, 33:]
    hand[4] = 0
    other = resized(hand, np.full(20, 0.13))
    assert np.allclose(size_of(other), 0.13) and not other[4].any(), "a lost frame stays lost"
    assert np.allclose(bones(other[[0]])[0], bones(hand[[0]])[0], atol=1e-5) and np.allclose(other[0, 0], hand[0, 0])


def test_a_slower_camera_keeps_the_letters_and_the_frames(samples):
    word = samples.composed("GABRIEL")
    for _ in range(20):
        seen = samples.slower_camera(word)
        assert seen.letters == word.letters and seen.hand.shape == word.hand.shape and np.isfinite(seen.hand).all()


def test_batches_have_examples_of_about_the_same_length(samples):
    found = batches(samples, 8, {"composed": 20, "nothing": 6, "in_spain": 6}, longest=80)
    groups = [next(found) for _ in range(8)]
    assert all(len(group) >= 5 for group in groups)
    assert max(len(one.hand) for group in groups for one in group) <= 80
    spread = [max(lengths) - min(lengths) for lengths in ([len(one.hand) for one in group] for group in groups)]
    assert np.median(spread) < 30
