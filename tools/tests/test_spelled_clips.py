from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
import pytest
import torch

sys.path[:0] = [str(Path(__file__).resolve().parents[1]), str(Path(__file__).resolve().parent)]

import letter_reader
from letter_reader import ANSWERS, LETTERS, RIGHT_HAND
from spelled_clips import (
    NUMBER_OF, Letter, SignFolder, SpelledInBelgium, SpelledInLibras, SpelledInSpain, alphabet_of, between, bones, cut_letters,
    hands_of, letters_of, load_letters, merge, mirrored, other_hand, save_letters, spelled_table, spelling_hand_right)
from spelling_folder import WRIST, hand_of, signing, spelling, write_folder


@pytest.fixture(scope="module")
def folder(tmp_path_factory):
    return write_folder(tmp_path_factory.mktemp("spelling"))


def test_letters_of_a_word():
    assert letters_of("João Pessoa") == "JOAOPESSOA"
    assert letters_of("Conceição") == "CONCEIÇAO"
    assert letters_of("Wi-Fi") == "WIFI"


def test_a_hand_is_its_bones():
    hands = np.stack([hand_of("A"), hand_of("B", 0.2)])
    directions, lengths = bones(hands)
    assert np.allclose(lengths, [[0.1] * 20, [0.2] * 20])
    assert np.allclose(hands_of(directions, lengths, hands[:, 0]), hands, atol=1e-6)


def test_one_letter_turns_into_the_next_without_shrinking():
    before, after = hand_of("A"), hand_of("M") + np.float32([0.3, 0, 0])
    way = between(before, after, 5)
    assert np.allclose(bones(way)[1], 0.1, atol=1e-5), "fingers do not get shorter on the way"
    travelled = [np.abs(hand - before).max() for hand in way]
    assert travelled == sorted(travelled) and 0 < travelled[0] < travelled[-1]
    assert np.allclose(way[2][0], (before[0] + after[0]) / 2, atol=1e-6)


def test_the_other_hand_is_described_as_the_network_describes_it():
    points = signing(3)
    points[10:40, 12:33] = points[10:40, RIGHT_HAND:] - np.float32([0, 0.6, 0])
    theirs = letter_reader.other_hand(torch.from_numpy(points)[None])[0].numpy()
    assert np.allclose(other_hand(points), theirs, atol=1e-5)


def test_the_hand_that_spells_goes_to_the_right():
    points = spelling("ANA")
    assert spelling_hand_right(points) is points
    assert np.allclose(spelling_hand_right(mirrored(points)), points)


def test_the_table_of_words_found_in_libras_can_be_used():
    rows = spelled_table()
    places = [(row["collection"], row["name"], row["take"], row["first"]) for row in rows]
    assert len(set(places)) == len(places), "the same recording twice"
    for row in rows:
        assert row["letters"] == "?" or set(row["letters"]) <= set(ANSWERS), row
        assert not row["last"] or int(row["first"] or 0) < int(row["last"]), row


def test_words_found_in_libras(folder):
    found = SpelledInLibras(SignFolder(folder.signs), folder.uece)
    assert {"CONTA", "CPF"} == {word for _, word, person in found.words if person.startswith("UECE")}
    assert {person.split()[0] for *_, person in found.words} == {"AVATAR", "UECE"}
    assert {person.split()[0] for *_, person in found.borrowed} == {"SIGNBANK"}, "quick signs, not spelling"
    assert all(word.isdigit() for _, word, _ in found.numbers)
    rows = [row for row in spelled_table() if row["collection"] == "signbank"]
    assert len(found.taken["signbank"]) == len(rows), "the unclear ones do not teach what a sign without letters is"


def test_words_of_spain_have_their_own_letters_and_speed(folder):
    spain = SpelledInSpain(folder.spelling / "spanish.npz")
    assert spain.tokens(0) == [NUMBER_OF[letter] for letter in "MADRID"]
    assert spain.tokens(3) == [NUMBER_OF["V"], NUMBER_OF["I"], NUMBER_OF["esG"], NUMBER_OF["O"]]
    assert spain.length(0) == 18, "36 frames at 30 per second"
    assert spain.points(0).shape == (18, 54, 3)


def test_a_word_of_belgium_with_what_is_around_it(folder):
    belgium = SpelledInBelgium(SignFolder(folder.signs))
    assert [belgium.person(word) for word in belgium.words] == [f"LSFB {number}" for number in range(6)]
    assert belgium.tested == {"LSFB 2"}
    word = belgium.sample(belgium.words[0], before=0, after=0)
    assert word.letters == [NUMBER_OF[letter] for letter in "MARIE"]
    assert np.allclose(word.hand[0], hand_of("M"), atol=1e-5) and np.allclose(word.hand[-1], hand_of("E"), atol=1e-5)
    assert len(belgium.sample(belgium.words[0], before=50, after=50).hand) > 4 * len(word.hand)


def test_letters_are_cut_between_their_neighbours():
    hand = spelling("ANA", 9)[:, RIGHT_HAND:]
    letters = cut_letters(hand, "ANA", [4, 13, 22])
    assert [len(letter.hand) for letter in letters] == [4, 5, 4]
    assert np.allclose(letters[1].hand, hand_of("N")) and np.allclose(letters[0].place, WRIST)
    hand[9:18] = 0
    assert cut_letters(hand, "ANA", [4, 13, 22])[1] is None, "the camera lost the hand"


def test_an_alphabet_keeps_the_whole_movement_of_some_letters():
    clips = {letter: spelling(letter, 30)[:, RIGHT_HAND:] for letter in LETTERS}
    clips["J"] = signing(9, 30)[:, RIGHT_HAND:]
    letters = alphabet_of(clips)
    assert set(letters) == set(LETTERS)
    assert [one.moves for one in letters["J"]] == [True]
    assert [one.moves for one in letters["A"]] == [False]
    assert [one.moves for one in letters["Y"]] == [True, False], "made alone it moves, in a word it does not"


def test_letters_are_stored_and_put_together(tmp_path):
    one = Letter(hand_of("A")[None], WRIST.astype(np.float32), False)
    two = Letter(np.stack([hand_of("Z")] * 4), WRIST.astype(np.float32), True)
    save_letters(tmp_path / "letters.npz", {"A": {"x": [one, one]}, "Z": {"y": [two]}})
    pool = merge([load_letters(tmp_path / "letters.npz"), {"A": {"x": [one], "y": [one]}}])
    assert {letter: {person: len(made) for person, made in people.items()} for letter, people in pool.items()} == {
        "A": {"x": 3, "y": 1}, "Z": {"y": 1}}
    assert np.allclose(pool["Z"]["y"][0].hand, two.hand) and pool["Z"]["y"][0].moves is True
