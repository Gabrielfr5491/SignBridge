"""Evaluate frozen Libras models and a two-model agreement rule, never deploy them."""
from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np
import onnxruntime as ort
import pandas as pd

from evaluate_repeat_confidence import CAMERA_THRESHOLD, best_softmax, summarize
from minds_repeat_dataset import SIGNERS, read_features
from train_export_onnx import _extract_split_tensors, validate_no_person_leakage
from train_minds_focus import TARGETS, VOCABULARY, assignment


def summarize_agreement(first: np.ndarray, second: np.ndarray, labels: np.ndarray,
                        threshold: float = CAMERA_THRESHOLD) -> dict[str, int]:
    left, left_confidence = best_softmax(first)
    right, right_confidence = best_softmax(second)
    agreed = left == right
    accepted = agreed & (left_confidence >= threshold) & (right_confidence >= threshold)
    return {
        "correct_accepted": int((accepted & (left == labels)).sum()),
        "incorrect_accepted": int((accepted & (left != labels)).sum()),
        "rejected": int((~accepted).sum()),
        "disagreed": int((~agreed).sum()),
    }


def candidate(directory: Path) -> ort.InferenceSession:
    labels = json.loads((directory / "expanded-16.labels.json").read_text(encoding="utf-8"))
    if tuple(labels["conceptIds"]) != VOCABULARY or labels.get("experimental") is not True:
        raise ValueError("Cannot compare models with a different or nonexperimental label manifest.")
    settings = ort.SessionOptions()
    settings.intra_op_num_threads = settings.inter_op_num_threads = 1
    return ort.InferenceSession(str(directory / "expanded-16.onnx"), sess_options=settings,
                                providers=["CPUExecutionProvider"])


def run(root: Path) -> dict:
    base = root / "minds-kinect-expand16"
    rhythm = root / "minds-kinect-expand16-tempo"
    real = root / "minds-kinect-expand16-focus"
    combined = root / "minds-kinect-expand16-focus-tempo"
    original = pd.read_parquet(base / "expanded-16.parquet")
    train, validation, test = (original[original["split"] == part] for part in ("train", "val", "test"))
    validate_no_person_leakage(train, validation, test)
    fresh = []
    for signer in (10, 11, 12):
        for gloss, label in TARGETS.items():
            key = (SIGNERS[signer - 1], label, f"{assignment(signer, gloss):02d}")
            fresh.append(read_features(real / "original-landmarks" / ("_".join(key) + ".json"), key))
    fresh = pd.DataFrame(fresh)
    if (len(validation), len(test), len(fresh)) != (32, 48, 6):
        raise ValueError("Unexpected evaluation cohort.")
    if set(fresh["sample_id"]) & set(original["sample_id"]):
        raise ValueError("The fresh audit must not reuse the original recordings.")

    sessions = {name: candidate(path) for name, path in {
        "base": base, "tempo": rhythm, "novos_clipes": real, "combinado": combined
    }.items()}
    result = {}
    for name, frame in (("validation", validation), ("test", test), ("fresh", fresh)):
        windows, labels = _extract_split_tensors(frame)
        predictions = {k: model.run(["logits"], {"landmarks": windows})[0] for k, model in sessions.items()}
        result[name] = {
            "total": len(labels),
            "candidates": {k: summarize(logits, labels) for k, logits in predictions.items()},
            "tempo_e_combinado_somente_se_concordarem": summarize_agreement(
                predictions["tempo"], predictions["combinado"], labels
            ),
        }
    return result


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path("tools/data/experiments"))
    args = parser.parse_args()
    print(json.dumps(run(args.root), indent=2))
