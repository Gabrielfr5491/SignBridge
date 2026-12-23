from __future__ import annotations

import json
import sys
from pathlib import Path

import numpy as np
import pytest
import torch

sys.path[:0] = [str(Path(__file__).resolve().parents[1]), str(Path(__file__).resolve().parent)]

from sign_clips import restore_splitter
from sign_movements import movement, signs_folder, small_splitter
from sign_splitter import cut, cuts, join, pieces
from train_sign_splitter import WINDOW, Conversations, LibrasRow, save, train, write_fixture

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


def test_trains_and_comes_back_from_the_file(folder, tmp_path):
    splitter = train(Conversations(folder), LibrasRow(folder, ["avatar"]), 2, small_splitter(), batch=2)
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
