import random

import numpy as np
import pytest
import torch

from infer_continuous_libras import infer
from minds_conv import Decoder, TemporalNet, features
from train_minds_conv import check_recordings, data, training_row
from train_minds_sequences import VOCAB


def test_training_excludes_test_signers_and_duplicate_recordings():
    with pytest.raises(ValueError, match="Only training"):
        data(None, None, None, None, "test")
    x = torch.randn(12, 186)
    with pytest.raises(ValueError, match="Duplicate"):
        check_recordings([({1: [x]}, [x.numpy()])])


def test_augmentation_does_not_modify_the_data():
    rng = random.Random(35)
    source = torch.ones(10, 186)
    clips = {i: [source] for i in range(1, len(VOCAB))}
    sample = (clips, [source.numpy()])
    observed = set()
    for _ in range(40):
        frames, targets = training_row(sample, rng)
        assert len(frames) == len(targets)
        assert torch.isfinite(frames).all()
        observed.update(targets.tolist())
    assert observed == set(range(len(VOCAB)))
    assert source.eq(1).all()


def test_temporal_conv_invariant_to_padding_and_decoder_round_trip(tmp_path):
    torch.manual_seed(7)
    x = np.random.default_rng(42).normal(size=(26, 186)).astype(np.float32)
    f = torch.from_numpy(features(x))[None]
    net = TemporalNet(f.shape[2], len(VOCAB)).eval()
    lengths = torch.tensor([len(x)])
    padded = torch.cat([f, torch.randn(1, 13, f.shape[-1])], dim=1)
    torch.testing.assert_close(net(f, lengths), net(padded, lengths)[:, : len(x)])
    state = {
        "networks": [net.state_dict()],
        "width": f.shape[-1],
        "features": 186,
        "glosses": VOCAB,
        "switch": 2,
        "bias": 0.1,
        "architecture": "minds_conv_v1",
        "artificial_sequences": True,
    }
    torch.save(state, tmp_path / "model.pt")
    np.save(tmp_path / "turn.npy", x)
    turns = infer(tmp_path / "model.pt", [tmp_path / "turn.npy"])
    assert turns["turns"][0]["glosses"] == Decoder(state)(x)
    assert turns["artificial_sequences"]


def test_training_data_can_be_compared_on_the_same_validation(tmp_path):
    from train_minds_conv import BACKGROUND
    from train_minds_sequences import CLASSES, SIGNERS
    from train_minds_temporal import CONTROLS

    rng = np.random.default_rng(20)
    for person in SIGNERS["train"] + SIGNERS["validation"]:
        for label in CLASSES + CONTROLS + BACKGROUND:
            for i in range(1, 6 if label in CLASSES else 2):
                np.save(
                    tmp_path / f"{label}Sinalizador{person}-{i}.npy",
                    rng.normal(size=(10, 186)).astype(np.float32),
                )

    def counts(split, baseline):
        rows = data(tmp_path, tmp_path, tmp_path, tmp_path, split, baseline)
        return sum(sum(map(len, clips.values())) + len(neg) for clips, neg in rows)

    assert counts("train", True) == 70
    assert counts("train", False) == 120
    assert counts("validation", False) == counts("validation", True) == 24


def test_isolated_confusion_counts_repetitions_and_abstentions():
    from evaluate_minds_conv import singles

    seen = singles([([], [3]), ([VOCAB[4]], [3]), ([VOCAB[3]], [3])], lambda x: x)
    assert seen[VOCAB[3]] == {
        "correct": 1,
        "other": 1,
        "empty": 1,
        "errors": {VOCAB[4]: 1},
    }
