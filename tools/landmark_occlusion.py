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


def mix_training_occlusion(windows: np.ndarray, rng: np.random.Generator,
                           *, short_gaps_only: bool = False) -> np.ndarray:
    """Leave one clean group; sample the selected dropout scenarios equally often."""
    out = windows.copy()
    scenarios = ("one-hand-gap",) if short_gaps_only else tuple(SCENARIOS)
    trial = rng.integers(0, len(scenarios) + 1, size=len(windows))
    for index, scenario in enumerate(scenarios, start=1):
        selected = trial == index
        out[selected] = mask_hands(windows[selected], rng, scenario)
    return out


def drift_hands(windows: np.ndarray, rng: np.random.Generator, magnitude: float) -> np.ndarray:
    """Simulate smooth tracker drift without inventing fingers or reviving a lost hand."""
    if windows.ndim != 3 or windows.shape[1:] != (SEQUENCE_LENGTH, FEATURES_PER_FRAME):
        raise ValueError("Expected landmarks shaped (batch, 30, 162).")
    if not np.isfinite(magnitude) or magnitude < 0:
        raise ValueError("Expected a finite nonnegative magnitude.")
    out = windows.copy()
    knots = np.linspace(0, SEQUENCE_LENGTH - 1, 5)
    frames = np.arange(SEQUENCE_LENGTH)
    for window in out:
        for hand_slice in HAND_SLICES:
            hand = window[:, hand_slice].reshape(SEQUENCE_LENGTH, 21, 3)
            tracked = np.any(hand != 0, axis=(1, 2))
            anchors = rng.uniform(-magnitude, magnitude, size=(len(knots), 3))
            offset = np.stack([np.interp(frames, knots, axis) for axis in anchors.T], axis=1)
            hand[tracked] += offset[tracked, None, :].astype(hand.dtype)
    return out


def mix_short_and_long_single_hand_gaps(windows: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    """Keep half the windows intact and expose both brief and prolonged single-hand misses."""
    if windows.ndim != 3 or windows.shape[1:] != (SEQUENCE_LENGTH, FEATURES_PER_FRAME):
        raise ValueError("Expected landmarks shaped (batch, 30, 162).")
    out = windows.copy()
    trial = rng.integers(0, 4, size=len(windows))
    for group, scenario in ((2, "one-hand-gap"), (3, "long-one-hand-gap")):
        selected = trial == group
        out[selected] = mask_hands(windows[selected], rng, scenario)
    return out
