from __future__ import annotations

import io
import pickle
import sys
from pathlib import Path

import numpy as np
import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from extract_foreign_signs import LandmarkPickle, layout, lsfb_name, picture_shape
from extract_open_signs import PlainPickle, label, signedu_clip
from extract_signbank import sign_name
from libras_vocabulary import avatar_signs


@pytest.mark.parametrize(("title", "name"), [
    ("Pagar", "PAGAR"), ("Bom dia", "BOM_DIA"), ("Pix", "PIX"), ("Se cuida!", "SE_CUIDA"),
    ("Em breve", "BREVE"), ("4º (quarto)", "QUARTO_LUGAR"), ("Cartão de débito", "CARTÃO_DE_DÉBITO"),
])
def test_titles_become_the_names_of_the_avatar(title, name):
    assert label(title) == avatar_signs().get(name, name)


@pytest.mark.parametrize(("file", "name"), [
    ("CASA2", "CASA"), ("BOM DIA", "BOM_DIA"), ("not-a-sign", "NOT_A_SIGN"),
    ("PÁSSARO", "AVE"),  # the avatar's name for the same sign
    ("GORILA", "GORILA"),  # not the avatar's sign for it, which is the one for every monkey
    ("QUARTO2", "QUARTO&CÔMODO"), ("COLAR", "GRUDAR"),  # the video shows this sense of the word
])
def test_files_of_the_signbank_become_the_names_of_the_list(file, name):
    assert sign_name(file) == name
    assert name in avatar_signs() or name == "NOT_A_SIGN"


def test_a_sign_with_one_or_two_hands_is_one_sign_in_lsfb():
    assert {lsfb_name(gloss) for gloss in ("PARLER", "parler-2h", "parler-1h+", "parler*")} == {"parler"}


@pytest.mark.parametrize("reader", [PlainPickle, LandmarkPickle])
def test_downloaded_pickle_cannot_run_code(reader):
    with pytest.raises(pickle.UnpicklingError, match="Refused"):
        reader(io.BytesIO(pickle.dumps(Path("x")))).load()


def test_signedu_hand_goes_to_the_closest_wrist():
    body = [[0.5, 0.2], [0.4, 0.4], [0.6, 0.4], [0.35, 0.6], [0.65, 0.6], [0.35, 0.8], [0.6, 0.3]]
    hand = [{"x": 0.6 + 0.001 * i, "y": 0.3, "z": 0.0} for i in range(21)]
    clip = signedu_clip({"quadros": [{"corpo": body, "pontos": hand, "proporcao": 1.0}] * 20, "quadros_por_segundo": 15})
    assert clip.shape == (20, 162)
    assert clip[:, 99:].any() and not clip[:, 36:99].any()
    assert clip[0, 15:18] == pytest.approx(clip[0, 99:102], abs=1e-5)


def test_shoulders_become_the_unit_and_hands_hang_from_the_wrists():
    arms = np.zeros((10, 12, 3), np.float32)
    arms[:, 0], arms[:, 1], arms[:, 5] = (2.2, 1, 0), (1.8, 1, 0), (1.6, 0.8, 0)
    hand = np.linspace(0, 0.2, 63, dtype=np.float32).reshape(1, 21, 3).repeat(10, 0) + 7
    points = layout(arms, np.zeros_like(hand), hand).reshape(10, 54, 3)
    assert points[0, 0].tolist() == pytest.approx([0.5, 0, 0]) and points[0, 1].tolist() == pytest.approx([-0.5, 0, 0])
    assert points[0, 33].tolist() == pytest.approx(points[0, 5].tolist())
    assert not points[:, 12:33].any()  # a hand of zeros was not seen


def test_finds_the_shape_of_the_picture_from_a_hand_that_turns():
    rng, clips = np.random.default_rng(0), []
    for _ in range(20):
        palm, angles = np.append(rng.normal(0, 0.1, (21, 2)), np.zeros((21, 1)), 1), np.linspace(0, 1.5, 12)
        turned = np.stack([palm @ np.array([[np.cos(a), np.sin(a), 0], [-np.sin(a), np.cos(a), 0], [0, 0, 1]]) for a in angles])
        clips.append(np.concatenate([np.zeros((12, 132)), (turned / [4 / 3, 1, 4 / 3]).reshape(12, 63), np.zeros((12, 63))], 1))
    assert picture_shape(clips) == 4 / 3
