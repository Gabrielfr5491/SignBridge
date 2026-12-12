"""Evaluate unmodified SignBridge confidence cutoffs and synthetic idle probes."""
from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np
import onnxruntime as ort
import pandas as pd

from dataset_miner import POSE_UPPER_COUNT
from train_export_onnx import _extract_split_tensors, validate_no_person_leakage

CAMERA_THRESHOLD = 0.55
PARTIAL_THRESHOLD = 0.70


def best_softmax(logits: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    if logits.ndim != 2 or not np.isfinite(logits).all():
        raise ValueError("Expected a finite batch of classification logits.")
    indices = logits.argmax(axis=1)
    shifted = np.exp(logits - logits.max(axis=1, keepdims=True))
    return indices, 1.0 / shifted.sum(axis=1)


def summarize(logits: np.ndarray, labels: np.ndarray) -> dict:
    predicted, confidence = best_softmax(logits)
    accepted = confidence >= CAMERA_THRESHOLD
    correct = predicted == labels
    return {
        "correct_top1": int(correct.sum()),
        "correct_accepted": int((accepted & correct).sum()),
        "incorrect_accepted": int((accepted & ~correct).sum()),
        "rejected": int((~accepted).sum()),
        "accepted_marked_partial": int((accepted & (confidence < PARTIAL_THRESHOLD)).sum()),
    }


def idle_probes(windows: np.ndarray) -> dict[str, np.ndarray]:
    pose_only = np.repeat(windows[:, :1, :], windows.shape[1], axis=1)
    pose_only[:, :, POSE_UPPER_COUNT * 3:] = 0
    steady = np.repeat(windows[:, windows.shape[1] // 2: windows.shape[1] // 2 + 1, :],
                       windows.shape[1], axis=1)
    return {"pose_only_static": pose_only, "frozen_mid_sign": steady}


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dataset", required=True, type=Path)
    parser.add_argument("--model", action="append", required=True, help="LABEL=PATH")
    args = parser.parse_args()
    table = pd.read_parquet(args.dataset)
    train, val, test = (table[table["split"] == split] for split in ("train", "val", "test"))
    if any(part.empty for part in (train, val, test)):
        raise ValueError("All three signer groups are required for overlap validation.")
    validate_no_person_leakage(train, val, test)
    windows, expected = _extract_split_tensors(test)
    probes = idle_probes(windows)
    options = ort.SessionOptions()
    options.intra_op_num_threads = options.inter_op_num_threads = 1
    results = {}
    for entry in args.model:
        label, path = entry.split("=", 1)
        model = ort.InferenceSession(path, sess_options=options, providers=["CPUExecutionProvider"])

        def run(batch: np.ndarray) -> np.ndarray:
            return model.run(["logits"], {"landmarks": batch})[0]

        results[label] = {
            **summarize(run(windows), expected),
            "synthetic_idle_above_threshold": {
                name: int((best_softmax(run(probe))[1] >= CAMERA_THRESHOLD).sum())
                for name, probe in probes.items()
            },
        }
    print(json.dumps({
        "windows": len(windows), "signers": int(test["signer_id"].nunique()),
        "reject_below": CAMERA_THRESHOLD, "partial_below": PARTIAL_THRESHOLD,
        "scope": "Classifier only. Static probes are synthetic. Segmenter and real camera false activations not measured.",
        "models": results,
    }, indent=2))


if __name__ == "__main__":
    main()
