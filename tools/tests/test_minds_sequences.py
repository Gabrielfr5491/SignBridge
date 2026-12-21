import random
from types import SimpleNamespace

import numpy as np
import pytest
import torch

from extract_phrase_frames import phrase_frame
from infer_continuous_libras import infer
from train_minds_sequences import SIGNERS, compose, train_pilot, CLASSES


def test_features_match_browser_layout():
    def points(n):
        return [SimpleNamespace(x=i, y=0, z=0) for i in range(n)]

    result = SimpleNamespace(pose_world_landmarks=points(17), left_hand_world_landmarks=[],
                             right_hand_world_landmarks=points(21),
                             face_blendshapes=[SimpleNamespace(score=0.8)])
    x = phrase_frame(result)
    assert x.shape == (186,)
    np.testing.assert_allclose(x[:3], [1.5, 0, 0])
    assert not x[12:73].any()
    assert x[73] == 1 and x[74] == pytest.approx(0.35 / 9)
    assert x[134] == pytest.approx(0.2)
    result.right_hand_world_landmarks = []
    assert phrase_frame(result) is None


def test_no_signer_overlap_and_boundary_for_repeats():
    people = sum(SIGNERS.values(), ())
    assert len(set(people)) == len(people)
    x = torch.ones(10, 186)
    frames, weak, labels = compose({1: [x]}, [1, 1], random.Random(42))
    assert frames.shape == (20, 186)
    assert weak[9] == weak[10] == 0
    assert weak[5] == weak[15] == 1
    assert labels == [1, 1]


def test_pilot_and_ordered_turns(tmp_path):
    rng = np.random.default_rng(42)
    for person in sum(SIGNERS.values(), ()):
        for label in CLASSES:
            file = tmp_path / f"{label}Sinalizador{person}-1.npy"
            np.save(file, rng.normal(size=(10, 186)))
    train_pilot(tmp_path, tmp_path, epochs=1)
    checkpoint = tmp_path / "minds-sequences.pt"
    output = infer(checkpoint, [file, file])
    assert output["artificial_sequences"]
    assert [t["turn"] for t in output["turns"]] == [1, 2]
    np.save(file, np.zeros((12, 162)))
    with pytest.raises(ValueError, match="186"):
        infer(checkpoint, [file])


def test_duplicate_recording_rejected(tmp_path):
    for person in sum(SIGNERS.values(), ()):
        for label in CLASSES:
            file = tmp_path / f"{label}Sinalizador{person}-1.npy"
            np.save(file, np.zeros((10, 186)))
    with pytest.raises(ValueError, match="Duplicate landmark sequence"):
        train_pilot(tmp_path, tmp_path, epochs=1)
