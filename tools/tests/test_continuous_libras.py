import json
import numpy as np
import pytest
import torch
from train_continuous_libras import ContinuousCTC, decode, edit_distance, read_manifest, train


def test_ctc_decoding_repeated_gloss_requires_blank():
    assert decode([1, 1, 0, 1, 2, 0], ["<blank>", "A", "B"]) == ["A", "A", "B"]
    assert edit_distance(["A", "B"], ["A"]) == 1


def test_padding_does_not_change_short_sequence_logits():
    torch.manual_seed(7)
    model = ContinuousCTC(4).eval()
    x = torch.randn(1, 12, 186)
    padded = torch.cat([x, torch.randn(1, 9, 186)], dim=1)
    with torch.no_grad():
        assert torch.allclose(model(x, torch.tensor([12])), model(padded, torch.tensor([12]))[:, :12])


def test_manifest_rejects_signer_overlap(tmp_path):
    rows = []
    for i, split in enumerate(["train", "validation", "test"]):
        file = f"{i}.npy"
        np.save(tmp_path / file, np.zeros((10, 186)))
        rows.append({"split": split, "signer": "same", "recording_id": str(i), "landmarks": file,
                     "glosses": ["A"], "license": "test-fixture", "consent_verified": True})
    path = tmp_path / "manifest.json"
    path.write_text(json.dumps(rows))
    with pytest.raises(ValueError, match="Signer leakage"):
        read_manifest(path)


def test_one_epoch_smoke_not_accuracy():
    torch.manual_seed(1)
    def rows():
        return [(torch.randn(12, 186), ["A", "B"]), (torch.randn(10, 186), [])]
    _, vocab, metrics = train({name: rows() for name in ["train", "validation", "test"]}, epochs=1)
    assert vocab == ["<blank>", "A", "B"]
    assert metrics["test"]["sentences"] == 1
    assert metrics["test"]["idle_controls"] == 1
    assert not metrics["production_ready"]


@pytest.mark.parametrize("split, turn, message", [
    ("test", 1, "Conversation leakage"),
    ("train", 0, "Duplicate conversation turn"),
    ("train", None, "turn index"),
])
def test_manifest_dialogue_constraints(tmp_path, split, turn, message):
    np.save(tmp_path / "clip.npy", np.zeros((10, 186)))
    row = {"split": "train", "signer": "a", "recording_id": "r1", "landmarks": "clip.npy",
           "glosses": ["A"], "license": "fixture", "consent_verified": True,
           "conversation_id": "meeting", "turn_index": 0}
    other = dict(row, split=split, signer="b", recording_id="r2", turn_index=turn)
    path = tmp_path / "manifest.json"
    path.write_text(json.dumps([row, other]))
    with pytest.raises(ValueError, match=message):
        read_manifest(path)
