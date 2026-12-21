"""Local one-example calibration. Each file must contain one isolated sign."""

import argparse
import json
from pathlib import Path

import numpy as np

from minds_temporal import motion_features

LABELS = ("BANHEIRO", "CINCO", "MEDO", "VACINA")


def sample(x):
    if x.ndim != 2 or len(x) < 8 or len(x) > 1800:
        raise ValueError("Expected one isolated sign, 8 to 1800 frames")
    motion = motion_features(x)[:, :-12]
    return motion[np.linspace(0, len(x) - 1, 24).round().astype(int)]


def distance(a, b):
    """Banded dynamic time warping over normalized pose and finger geometry."""
    costs = ((a[:, None] - b[None, :]) ** 2).mean(axis=2)
    row = np.full(len(b) + 1, np.inf)
    row[0] = 0
    for i in range(1, len(a) + 1):
        nxt = np.full(len(b) + 1, np.inf)
        for j in range(max(1, i - 5), min(len(b), i + 5) + 1):
            nxt[j] = costs[i - 1, j - 1] + min(row[j - 1], row[j], nxt[j - 1])
        row = nxt
    return float(np.sqrt(row[-1] / len(a)))


class PersonalModel:
    def __init__(self, examples):
        if len(examples) != len(LABELS):
            raise ValueError("One example per class required")
        self.templates = [sample(x) for x in examples]
        self.separation = [
            min(distance(x, y) for j, y in enumerate(self.templates) if i != j)
            for i, x in enumerate(self.templates)
        ]
        if min(self.separation) < 1e-6:
            raise ValueError("Indistinguishable examples")

    def rank(self, frames):
        x = sample(frames)
        ranked = sorted((distance(x, ref), i) for i, ref in enumerate(self.templates))
        (best, idx), (runner_up, _) = ranked[:2]
        return idx, best / self.separation[idx], best / max(runner_up, 1e-8)

    def predict(self, frames, thresholds):
        idx, radius, ratio = self.rank(frames)
        if radius > thresholds["radius"] or ratio > thresholds["ratio"]:
            return None
        return LABELS[idx]


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--calibration", required=True, type=Path)
    parser.add_argument(
        "--examples",
        type=Path,
        required=True,
        nargs=4,
        metavar=("BANHEIRO", "CINCO", "MEDO", "VACINA"),
    )
    parser.add_argument("clip", type=Path)
    args = parser.parse_args()
    thresholds = json.loads(args.calibration.read_text())["thresholds"]
    model = PersonalModel([np.load(p, allow_pickle=False) for p in args.examples])
    guess = model.predict(np.load(args.clip, allow_pickle=False), thresholds)
    print(json.dumps({"research_only": True, "isolated_sign": guess}))
