"""Invented recordings for the tests of the sign matcher and of the splitter."""

from __future__ import annotations

from pathlib import Path

import numpy as np
import torch

from sign_clips import SignClips, pack
from sign_matcher import AVATAR
from sign_splitter import SignSplitter

PEOPLE = 4


def movement(kind: float, seed: int = 0, count: int = 40) -> np.ndarray:
    """The right hand goes up, to a place that depends on the sign, and comes down."""
    rng = np.random.default_rng(seed)
    path = np.sin(np.linspace(0, np.pi, count))[:, None]
    frames = np.zeros((count, 162), np.float32)
    frames[:, 0], frames[:, 3], frames[:, 7], frames[:, 10] = 0.5, -0.5, -0.7, -0.7
    frames[:, 12:15], frames[:, 36:99] = (0.6, -1.2, 0.0), rng.normal(0, 0.1, 63) + np.tile((0.6, -1.2, 0.0), 21)
    frames[:, 15:18] = np.array([-0.6, -0.5, 0.2]) + path * np.array([np.cos(kind), 1.0, np.sin(kind)])
    fingers = np.stack([np.linspace(0, 0.4, 21), np.linspace(0, 0.1 * kind, 21), np.sin(np.arange(21) * kind) * 0.1], 1)
    frames[:, 99:162] = (frames[:, None, 15:18] + fingers).reshape(count, -1)
    return frames


def small_splitter() -> SignSplitter:
    torch.manual_seed(0)
    return SignSplitter(width=8, layers=2)


def signs_folder(folder: Path) -> Path:
    """Twelve signs of the avatar. Four people of one set and one of another made eight of them."""
    splitter = small_splitter()
    pack("avatar", ((movement(k), f"S{k}", AVATAR) for k in range(12)), splitter, folder)
    pack("minds", ((movement(k, take), f"S{k}", f"MINDS {p:02d}") for k in range(8) for p in range(PEOPLE) for take in range(2)),
         splitter, folder)
    pack("synae", ((movement(k, 9), f"S{k}", "SYNAE 1") for k in range(8)), splitter, folder)
    return folder


def load(folder: Path) -> SignClips:
    return SignClips.load(folder, ["avatar", "synae", "minds"])
