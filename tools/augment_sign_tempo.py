"""Augment only real training recordings with faster/slower timing inside a sign."""
from __future__ import annotations

import argparse
from pathlib import Path

import numpy as np
import pandas as pd

from dataset_miner import FEATURES_PER_FRAME, SEQUENCE_LENGTH, save_parquet

EXPONENTS = (0.72, 1.35)


def tempo_warp(landmarks: np.ndarray, exponent: float) -> np.ndarray:
    """Remap time monotonically and keep the start/end plus geometry unchanged."""
    if landmarks.shape != (SEQUENCE_LENGTH, FEATURES_PER_FRAME):
        raise ValueError("Unexpected landmark window shape.")
    if not np.isfinite(exponent) or exponent <= 0:
        raise ValueError("Expected a positive finite tempo exponent.")
    positions = np.linspace(0.0, 1.0, SEQUENCE_LENGTH)
    source = positions ** exponent * (SEQUENCE_LENGTH - 1)
    left = np.floor(source).astype(int)
    right = np.minimum(left + 1, SEQUENCE_LENGTH - 1)
    progress = (source - left).astype(np.float32)[:, None]
    return (landmarks[left] * (1 - progress) + landmarks[right] * progress).astype(np.float32)


def with_tempo(table: pd.DataFrame) -> pd.DataFrame:
    rows = []
    for row in table[(table["split"] == "train") & ~table["is_augmented"]].to_dict("records"):
        window = np.asarray(row["features"], dtype=np.float32).reshape(SEQUENCE_LENGTH, FEATURES_PER_FRAME)
        for counter, exponent in enumerate(EXPONENTS, start=1):
            rows.append({
                **row,
                "sample_id": f"{row['sample_id']}_tempo{counter}",
                "features": tempo_warp(window, exponent).ravel().tolist(),
                "is_augmented": True,
            })
    if not rows:
        raise ValueError("No real training windows for tempo augmentation.")
    return pd.concat([table, pd.DataFrame(rows)], ignore_index=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--dataset", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    save_parquet(with_tempo(pd.read_parquet(args.dataset)), args.output)
