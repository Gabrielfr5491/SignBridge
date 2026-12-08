"""Reproducible hand-tracking dropout using the runtime's missing-hand encoding."""

import numpy as np

from dataset_miner import FEATURES_PER_FRAME, SEQUENCE_LENGTH

HAND_SLICES = (slice(36, 99), slice(99, 162))
SCENARIOS = {
    "one-hand-gap": (1, 6, 12),
    "two-hand-gaps": (2, 12, 20),
    "long-one-hand-gap": (1, 24, 30),
}


def mask_hands(windows: np.ndarray, rng: np.random.Generator, scenario: str) -> np.ndarray:
    """Zero contiguous frames for one or two hands, without touching pose or input."""
    if windows.ndim != 3 or windows.shape[1:] != (SEQUENCE_LENGTH, FEATURES_PER_FRAME):
        raise ValueError("Expected landmarks shaped (batch, 30, 162).")
    hand_count, min_frames, max_frames = SCENARIOS[scenario]
    out = windows.copy()
    for window in out:
        for hand in rng.permutation(2)[:hand_count]:
            length = int(rng.integers(min_frames, max_frames + 1))
            first = int(rng.integers(0, SEQUENCE_LENGTH - length + 1))
            window[first:first + length, HAND_SLICES[hand]] = 0
    return out


def mix_training_occlusion(windows: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    """Leave about one quarter clean; simulate each dropout scenario equally often."""
    out = windows.copy()
    trial = rng.integers(0, len(SCENARIOS) + 1, size=len(windows))
    for index, scenario in enumerate(SCENARIOS, start=1):
        selected = trial == index
        out[selected] = mask_hands(windows[selected], rng, scenario)
    return out
