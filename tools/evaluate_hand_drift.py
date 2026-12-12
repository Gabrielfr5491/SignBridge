"""Measure hand-track robustness on fixed held-out landmark windows."""
from __future__ import annotations

import argparse
import json
from pathlib import Path

import numpy as np
import pandas as pd

from evaluate_minds_candidates import candidate
from evaluate_repeat_confidence import summarize
from landmark_occlusion import drift_hands, mask_hands
from minds_repeat_dataset import SIGNERS, read_features
from train_export_onnx import _extract_split_tensors, validate_no_person_leakage
from train_minds_focus import TARGETS, assignment


def run(root: Path, with_mixed: bool = False) -> dict:
    tempo = root / "minds-kinect-expand16-tempo"
    trained = root / "minds-kinect-hand-drift16"
    short = root / "minds-kinect-short-hand-gaps16"
    source = pd.read_parquet(tempo / "expanded-16.parquet")
    train, val, test = (source[source["split"] == split] for split in ("train", "val", "test"))
    validate_no_person_leakage(train, val, test)
    windows, labels = _extract_split_tensors(test)
    gaps = mask_hands(windows, np.random.default_rng(7246), "one-hand-gap")
    cases = {
        "clean": windows,
        "hand_drift": drift_hands(windows, np.random.default_rng(9121), magnitude=0.08),
        "one_hand_gap": gaps,
        "long_one_hand_gap": mask_hands(windows, np.random.default_rng(7246), "long-one-hand-gap"),
        "gap_and_drift": drift_hands(gaps, np.random.default_rng(9121), magnitude=0.08),
    }
    directories = {"tempo": tempo, "drift": trained, "short_gaps": short}
    if with_mixed:
        directories["single_hand_mix"] = root / "minds-kinect-mixed-hand-gaps16"
    sessions = {name: candidate(directory) for name, directory in directories.items()}

    def compare(features, expected):
        return {name: summarize(model.run(["logits"], {"landmarks": features})[0], expected)
                for name, model in sessions.items()}

    focus = root / "minds-kinect-expand16-focus"
    fresh = []
    for signer in (10, 11, 12):
        for gloss, label in TARGETS.items():
            key = (SIGNERS[signer - 1], label, f"{assignment(signer, gloss):02d}")
            fresh.append(read_features(focus / "original-landmarks" / ("_".join(key) + ".json"), key))
    fresh_windows, fresh_labels = _extract_split_tensors(pd.DataFrame(fresh))
    return {
        "test_windows": len(windows),
        "test_people": int(test["signer_id"].nunique()),
        "fresh_windows": len(fresh_windows),
        "conditions": {name: compare(features, labels) for name, features in cases.items()},
        "fresh_unmodified": compare(fresh_windows, fresh_labels),
        "scope": "Artificial landmark corruption for model robustness, not a landmark detector or live camera test.",
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path("tools/data/experiments"))
    parser.add_argument("--with-mixed", action="store_true")
    args = parser.parse_args()
    print(json.dumps(run(args.root, args.with_mixed), indent=2))
