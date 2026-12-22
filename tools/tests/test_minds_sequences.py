import random
from types import SimpleNamespace

import numpy as np
import pytest
import torch

from extract_phrase_frames import phrase_frame
from infer_continuous_libras import infer
from train_minds_sequences import CLASSES, SIGNERS, compose, train_pilot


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


def test_varied_tempo_keeps_source_unchanged_and_one_visible_hand():
    x = torch.ones(20, 186)
    rng = random.Random(73)
    varied = [compose({1: [x]}, [1], rng, augment=True, varied_tempo=True)
              for _ in range(30)]
    assert max(len(frames) for frames, _, _ in varied) > 24
    assert any((frames[:, [12, 73]] == 0).any() for frames, _, _ in varied)
    for frames, weak, _ in varied:
        assert 10 <= len(frames) == len(weak) <= 55
        assert (frames[:, [12, 73]].sum(1) >= 1).all()
    assert x.eq(1).all()


def test_comparison_needs_both_new_takes(tmp_path):
    from evaluate_minds_sequences import compare

    for person in SIGNERS["test"]:
        for label in CLASSES:
            np.save(tmp_path / f"{label}Sinalizador{person}-4.npy", np.ones((12, 186)))
    with pytest.raises(ValueError, match="Both recordings"):
        compare(tmp_path, None, None)


def test_only_reviewed_glosses_are_translated():
    from review_signbridge import review

    inputs = iter(["", "EU TER MEDO [PONTO]"])
    seen = []
    output = []

    def translate(text):
        seen.append(text)
        return {"direction": "gloss-to-pt", "candidate": "Eu tenho medo."}

    review([{"turn": 1, "glosses": ["NUM_FIVE"]}, {"turn": 2, "glosses": ["NOUN_FEAR"]}],
           translate, ask=lambda _: next(inputs), show=output.append)
    assert seen == ["EU TER MEDO [PONTO]"]
    assert "CINCO" in output[0] and "MEDO" in output[1]
    assert output[2].endswith("Eu tenho medo.")
