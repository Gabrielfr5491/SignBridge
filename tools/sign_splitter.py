"""Where each sign starts and ends when several are made one after the other, without lowering the hands.

The network learned it from annotated conversations of another sign language and from Libras signs put in a row
(``train_sign_splitter.py``). It has no vocabulary: it only sees when a movement is a sign and when the hands are on
their way to the next one. ``sign_matcher.py`` then says what each piece looks like.
"""

from __future__ import annotations

from typing import Callable

import numpy as np
import torch
import torch.nn.functional as F
from torch import nn

from sign_matcher import SignFeatures

WIDTH, LAYERS = 96, 8
SHORTEST = 4  # frames of the camera (15 per second)
MARGIN = 1  # frames kept on each side of a piece
INSIDE = 0.5  # a frame with at least this probability belongs to a sign
START = 0.5  # a frame with more than this probability, the highest around, starts one
MOST_JOINED = 3  # pieces that may be one sign


class SplitFeatures(nn.Module):
    """What ``SignFeatures`` sees in each frame, and how it changed in one and in three frames."""

    SIZE = 3 * SignFeatures.SIZE

    def __init__(self) -> None:
        super().__init__()
        self.still = SignFeatures()

    def forward(self, points: torch.Tensor) -> torch.Tensor:
        still = self.still(points)
        last = F.pad(still[:, 1:] - still[:, :-1], (0, 0, 1, 0))
        longer = F.pad(still[:, 3:] - still[:, :-3], (0, 0, 3, 0))
        return torch.cat([still, last * 2, longer], -1)


class SignSplitter(nn.Module):
    """(B, T, 54, 3) to (B, T, 2) logits: inside a sign, and first frame of a sign. It sees about two seconds around."""

    def __init__(self, width: int = WIDTH, layers: int = LAYERS, dropout: float = 0.1) -> None:
        super().__init__()
        self.features = SplitFeatures()
        self.enter = nn.Sequential(
            nn.Linear(SplitFeatures.SIZE, width), nn.LayerNorm(width), nn.ReLU(), nn.Dropout(dropout))
        self.across_time = nn.ModuleList(
            nn.Conv1d(width, width, 5, padding=2 * d, dilation=d, groups=8)
            for d in (2 ** (layer % 4) for layer in range(layers)))
        self.across_width = nn.ModuleList(nn.Sequential(
            nn.LayerNorm(width), nn.Linear(width, 2 * width), nn.ReLU(), nn.Dropout(dropout), nn.Linear(2 * width, width)
        ) for _ in range(layers))
        self.leave = nn.Linear(width, 2)

    def forward(self, points: torch.Tensor) -> torch.Tensor:
        with torch.no_grad():
            features = self.features(points)
        x = self.enter(features)
        for time, width in zip(self.across_time, self.across_width):
            x = x + F.relu(time(x.transpose(1, 2))).transpose(1, 2)
            x = x + width(x)
        return self.leave(x)


class SplitterFile(nn.Module):
    """What the site runs: (1, T, 162) to (1, T, 2) probabilities."""

    def __init__(self, splitter: SignSplitter) -> None:
        super().__init__()
        self.splitter = splitter

    def forward(self, frames: torch.Tensor) -> torch.Tensor:
        return self.splitter(frames.unflatten(2, (54, 3))).sigmoid()


def pieces(probabilities: np.ndarray, inside: float = INSIDE, start: float = START, shortest: int = 2) -> list[tuple[int, int]]:
    """First and last frame of each sign: it lasts until it is over or another one starts."""
    found: list[tuple[int, int]] = []
    first: int | None = None
    for t, (within, starts) in enumerate(probabilities):
        begins = starts > start and starts >= probabilities[max(0, t - 2) : t + 3, 1].max()
        if first is not None and (within < inside or (begins and t - first >= 2)):
            found.append((first, t - 1))
            first = None
        if first is None and (begins or within >= inside + 0.1):
            first = t
    if first is not None:
        found.append((first, len(probabilities) - 1))
    return [(a, b) for a, b in found if b - a + 1 >= shortest]


@torch.no_grad()
def probabilities(splitter: SignSplitter, frames: np.ndarray) -> np.ndarray:
    points = torch.from_numpy(np.asarray(frames, np.float32)).reshape(1, -1, 54, 3)
    return splitter.eval()(points).sigmoid()[0].numpy()


def cuts(splitter: SignSplitter, frames: np.ndarray) -> list[tuple[int, int]]:
    """First and last frame of each piece, as the site finds them. ``frames`` has the leading hand on the right."""
    return pieces(probabilities(splitter, frames), shortest=SHORTEST)


def cut(frames: np.ndarray, first: int, last: int) -> np.ndarray:
    return frames[max(0, first - MARGIN) : last + 1 + MARGIN]


def join(likeness: Callable[[int, int], float], count: int) -> list[tuple[int, int]]:
    """First and last piece of each sign. "Bom dia" is one sign of the list made of two movements.

    ``likeness(first, last)`` is the similarity of those pieces, taken as one sign, with the closest sign of the list.
    Neighbours are one sign when together they look more like one than each of them does, on average.
    """
    best, starts = [0.0], []
    for last in range(count):
        value, first = max((best[first] + (last - first + 1) * likeness(first, last), first)
                           for first in range(max(0, last - MOST_JOINED + 1), last + 1))
        best.append(value)
        starts.append(first)
    signs: list[tuple[int, int]] = []
    last = count - 1
    while last >= 0:
        signs.insert(0, (starts[last], last))
        last = starts[last] - 1
    return signs
