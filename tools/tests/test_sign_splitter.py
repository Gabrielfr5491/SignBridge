from __future__ import annotations

import json
import sys
from pathlib import Path

import numpy as np
import pytest
import torch

sys.path[:0] = [str(Path(__file__).resolve().parents[1]), str(Path(__file__).resolve().parent)]

from cut_sentence_signs import Sentence, write
from sign_clips import restore_splitter
from sign_movements import movement, signs_folder, small_splitter
from sign_splitter import cut, cuts, join, pieces
from train_sign_matcher import fold_of_person, fold_of_sentence
from train_sign_splitter import (
    WINDOW, Conversations, LibrasRow, LibrasSentences, evaluate_sentences, save, train, write_fixture,
)

torch.set_num_threads(1)  # faster for networks this small
FIXTURES = Path(__file__).resolve().parents[2] / "tests" / "SignBridge.Tests" / "Fixtures"


@pytest.fixture(scope="module")
def folder(tmp_path_factory) -> Path:
    """Ten people of LSFB, each in a recording of eight signs without lowering the hands."""
    folder = signs_folder(tmp_path_factory.mktemp("signs"))
    stored, recordings, place = [], [], 0
    for person in range(10):
        frames = np.concatenate([movement(k, person, 25) for k in range(8)])
        signs = [[25 * k + 5, 25 * k + 20, f"sign-{k}"] for k in range(8)]
        recordings.append({"person": f"LSFB {person}", "first": place, "last": place + len(frames) - 1, "signs": signs})
        stored.append(frames.astype(np.float16))
        place += len(frames)
    np.save(folder / "lsfb.npy", np.concatenate(stored))
    (folder / "lsfb.json").write_text(json.dumps({"recordings": recordings}), encoding="utf-8")
    return folder


TEXTS = ("Quero pagar", "Faltou luz", "Quero falar", "A luz voltou")
MARKS = (0, 1, 3, 7)  # no mark is halfway between two others, where the hands pass from one sentence to the next


@pytest.fixture(scope="module")
def sentences(folder) -> Path:
    """Four people sign four sentences of three signs. The left elbow says who it is and which sentence."""
    signed = []
    for person in range(4):
        for number, text in enumerate(TEXTS):
            frames = np.concatenate([movement(k + number, person, 15) for k in range(3)])
            frames[:, 6], frames[:, 7] = MARKS[person], MARKS[number]
            signs = [(f"S{k}", (15 * k + 3, 15 * k + 11)) for k in range(3)]
            signed.append(Sentence(text, f"INFORMANTE {person}", frames, signs, complete=(person, number) != (2, 1)))
    write(signed, folder)
    return folder


def answers(count: int, inside: list[range], starts: list[int]) -> np.ndarray:
    found = np.zeros((count, 2))
    for frames in inside:
        found[list(frames), 0] = 0.9
    found[starts, 1] = 0.9
    return found


def test_a_sign_lasts_until_it_is_over_or_another_one_starts():
    assert pieces(answers(20, [range(3, 9), range(12, 18)], [3, 12])) == [(3, 8), (12, 17)]
    assert pieces(answers(20, [range(3, 18)], [3, 10])) == [(3, 9), (10, 17)]
    assert pieces(answers(20, [range(3, 5)], [3]), shortest=4) == []
    assert pieces(answers(20, [], [])) == []


def test_cutting_keeps_a_margin_inside_the_recording():
    frames = np.arange(10)
    assert cut(frames, 3, 5).tolist() == [2, 3, 4, 5, 6]
    assert cut(frames, 0, 9).tolist() == frames.tolist()


def test_neighbours_are_one_sign_when_together_they_look_more_like_one():
    likeness = {(0, 0): 0.4, (1, 1): 0.4, (2, 2): 0.8, (0, 1): 0.7, (1, 2): 0.5, (0, 2): 0.5}
    assert join(lambda a, b: likeness[a, b], 3) == [(0, 1), (2, 2)]


def test_signs_that_look_as_good_alone_stay_apart():
    assert join(lambda a, b: 0.6, 4) == [(k, k) for k in range(4)]
    assert join(lambda a, b: 0.6, 0) == []


def test_examples_say_where_each_sign_is(folder):
    talk = Conversations(folder)
    assert len(talk.left_out) == 1
    frames, wanted = talk.window(0, 0, 60)
    assert frames.shape == (60, 162)
    assert wanted[[3, 9], 0].tolist() == [1, 1] and wanted[0, 0] == 0  # signed at 25 pictures per second, seen at 15
    assert np.flatnonzero(wanted[:, 1]).tolist() == [3, 18, 33, 48]

    row, rng = LibrasRow(folder, ["avatar", "minds"]), np.random.default_rng(0)
    for _ in range(5):
        frames, wanted = row.window(WINDOW, rng)
        assert frames.shape == (WINDOW, 162) and np.isfinite(frames).all()
        assert wanted[:, 1].sum() >= 2 and (wanted[wanted[:, 1] == 1, 0] == 1).all()


def test_real_sentences_say_where_one_sign_gives_way_to_the_next(sentences):
    row, rng = LibrasSentences(sentences), np.random.default_rng(0)
    assert len(row.known) == 15 and not row.left_out, "one of the sixteen has a sign that was not clearly seen"
    for _ in range(5):
        frames, wanted = row.window(WINDOW, rng)
        assert frames.shape == (WINDOW, 162) and np.isfinite(frames).all()
        starts = np.flatnonzero(wanted[:, 1])
        assert len(starts) >= 4 and (wanted[starts, 0] == 1).all()
        assert (np.diff(starts) >= 8).all(), "one start for each sign"


def test_a_test_run_never_sees_the_people_or_the_sentences_left_out(sentences):
    row, rng = LibrasSentences(sentences, fold=0), np.random.default_rng(0)
    out = {number for number, text in enumerate(TEXTS) if fold_of_sentence(text) == 0}
    assert 0 < len(out) < 4
    seen = np.concatenate([row.window(WINDOW, rng)[0][:, 6:8] for _ in range(30)])
    marked = {(person, number) for person in range(4) for number in range(4) if [MARKS[person], MARKS[number]] in seen.tolist()}
    assert marked == {(person, number) for person in (1, 3) for number in range(4) if number not in out}
    assert {fold_of_person(f"INFORMANTE {person}") for person in (1, 3)} == {1}
    assert len(row.left_out) == 2 * len(out) - (1 in out)


def test_counts_the_signs_of_a_sentence_that_come_out_as_one_piece(sentences, monkeypatch):
    row = LibrasSentences(sentences, fold=0)
    monkeypatch.setattr("train_sign_splitter.cuts", lambda splitter, frames: [(3, 11), (18, 26), (38, 44)])
    assert evaluate_sentences(small_splitter(), row) == {"pieces per sign": 1, "signs in one piece": pytest.approx(2 / 3)}


def test_trains_and_comes_back_from_the_file(sentences, tmp_path):
    others = [(LibrasRow(sentences, ["avatar"]), 0.4), (LibrasSentences(sentences), 0.4)]
    splitter = train(Conversations(sentences), others, 2, small_splitter(), batch=4)
    save(splitter, tmp_path / "splitter.pt")
    again = restore_splitter(tmp_path / "splitter.pt")
    assert cuts(again, movement(1)) == cuts(splitter, movement(1))
    assert all(torch.equal(a, b) for a, b in zip(again.state_dict().values(), splitter.state_dict().values()))


def test_the_servers_fixture_is_what_this_program_writes(tmp_path):
    write_fixture(tmp_path)
    ours, theirs = (json.loads((folder / "tiny-libras-segments.json").read_text(encoding="utf-8"))
                    for folder in (tmp_path, FIXTURES))
    assert ours["frames"] == theirs["frames"]
    assert np.allclose(ours["expected"], theirs["expected"], atol=1e-4)
