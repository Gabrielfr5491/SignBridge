from __future__ import annotations

import json
import sys
import zipfile
from pathlib import Path

import numpy as np

sys.path[:0] = [str(Path(__file__).resolve().parents[1]), str(Path(__file__).resolve().parent)]

from extract_spelling import hand_of_picture, pictures, spanish, spanish_word
from letter_reader import MIDDLE, RIGHT_HAND
from spelled_clips import PICTURES, SpelledInSpain, load_letters
from spelling_folder import hand_of


def seen(points: np.ndarray) -> list[dict]:
    return [dict(zip("xyz", map(float, point))) for point in points]


def test_only_words_made_of_letters_are_kept():
    assert [spanish_word(label) for label in ("Ourense", "MARÍA", "de la O", "AP-9", "NOT FOUND: x", "España")] == [
        "OURENSE", "MARIA", "DELAO", "", "", "ESPAÑA"]


def test_spanish_words_are_stored_as_the_site_sees_people(tmp_path):
    """A picture twice as wide as high, whose coordinates go from 0 to 1 and grow downwards. The left hand spells."""
    body = np.zeros((33, 3))
    body[11], body[12] = (0.6, 0.5, 0), (0.4, 0.5, 0)
    hand = hand_of("A") * 0.1 + np.array([0.7, 0.4, 0])
    frames = [{"pose": {"keypoints": seen(body)}, "left_hand": {"keypoints": seen(hand)}, "right_hand": None}] * 12
    with zipfile.ZipFile(tmp_path / "raw.zip", "w") as files:
        files.writestr("kps/esaude_p7_train_0001.json", json.dumps({"metadata": {"label": "LUGO"}, "frames": frames}))
        files.writestr("kps/esaude_p7_train_0002.json", json.dumps({"metadata": {"label": "112"}, "frames": frames}))
        files.writestr("kps/esaude_p8_test_0003.json", json.dumps(
            {"metadata": {"label": "VIGO"}, "frames": [{"pose": None, "left_hand": None, "right_hand": None}]}))
    spanish(tmp_path / "raw.zip", tmp_path / "out")
    spain = SpelledInSpain(tmp_path / "out" / "spanish.npz")
    assert (spain.words, spain.people, spain.sets, spain.speeds) == (["LUGO"], ["p7@esaude"], ["train"], [25])
    points = spain.points(0)
    assert np.allclose(points[0, :2, :2], [[0.5, 0], [-0.5, 0]], atol=1e-5), "shoulders one apart, around the origin"
    assert points[:, RIGHT_HAND:].any() and not points[:, 12:RIGHT_HAND].any(), "mirrored: the right hand spells"
    assert points[0, RIGHT_HAND, 1] > 0, "above the shoulders is up"


def test_the_hand_of_a_picture_is_a_right_hand_of_the_usual_size(tmp_path):
    hand = hand_of("L") * np.float32([1, -1, -1])
    right = hand_of_picture(hand, 1.0)
    left = hand_of_picture(hand * np.float32([-1, 1, 1]), 1.0)
    assert np.allclose(right, left, atol=1e-6) and np.allclose(right[0], 0)
    assert 0.2 < np.linalg.norm(right[MIDDLE]) <= 0.34

    for name, points in (("L_1", hand), ("L_2", hand), ("H_1", hand), ("A_1", hand[:5])):
        (tmp_path / f"{name}.json").write_text(json.dumps(seen(points)))
    pictures(tmp_path, tmp_path / "out")
    assert {letter: len(people[PICTURES]) for letter, people in load_letters(tmp_path / "out" / "pictures.npz").items()} == {"L": 2}
