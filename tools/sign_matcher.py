"""Compare what a person signed with one or a few examples of each sign, instead of learning every sign by heart.

``libras_sequence.py`` needs several people per sign. Most signs have a video of a single person, or only the movement
the 3D avatar makes. This network learns one thing from all of them: whether two movements are the same sign. A sign
is then added by showing it one example.

The network sees a fixed number of moments of one sign, with the leading hand on the right. Everything derived from
the 162 values is computed inside the exported graph.
"""

from __future__ import annotations

from itertools import groupby
from typing import Sequence

import numpy as np
import torch
import torch.nn.functional as F
from torch import nn

from libras_sequence import mirror, raised_hands

MOMENTS = 32  # what the network sees
STORED = 64  # what training keeps of a clip, so that changing its tempo does not repeat moments
AVATAR = "AVATAR"
# Point numbers inside the 162-value layout.
SIDES = ((4, 2, 12), (5, 3, 33))  # wrist, elbow and first hand point of the left and of the right
HAND_POINTS = 21
FINGERS = [[0, 1 + 4 * f, 2 + 4 * f, 3 + 4 * f, 4 + 4 * f] for f in range(5)]
BONE_STARTS = [p for finger in FINGERS for p in finger[:-1]]
BONE_ENDS = [p for finger in FINGERS for p in finger[1:]]
LOWERED = 0.12  # how far below the elbow a wrist is when the arm is resting
DEGREES = np.pi / 180


def leading_hand_right(frames: np.ndarray) -> np.ndarray:
    """The clip as a right-handed person signs it."""
    left, right = raised_hands(frames).T
    return mirror(frames) if (left & ~right).sum() > (right & ~left).sum() + 3 else frames


def moments(frames: np.ndarray, count: int = MOMENTS) -> np.ndarray:
    """``count`` evenly spaced frames, repeating or skipping some: a blend would invent half-visible hands."""
    return frames[np.linspace(0, len(frames) - 1, count).round().astype(int)]


def _rotations(angles: torch.Tensor) -> torch.Tensor:
    x, y, z = angles.unbind(-1)
    one, zero = torch.ones_like(x), torch.zeros_like(x)
    shape = (*x.shape, 3, 3)
    around_x = torch.stack([one, zero, zero, zero, x.cos(), -x.sin(), zero, x.sin(), x.cos()], -1).view(shape)
    around_y = torch.stack([y.cos(), zero, y.sin(), zero, one, zero, -y.sin(), zero, y.cos()], -1).view(shape)
    around_z = torch.stack([z.cos(), -z.sin(), zero, z.sin(), z.cos(), zero, zero, zero, one], -1).view(shape)
    return around_z @ around_y @ around_x


def _drift(batch: int, count: int, values: int, scale: float) -> torch.Tensor:
    knots = torch.randn(batch, values, 5) * scale
    return F.interpolate(knots, size=count, mode="linear", align_corners=True).transpose(1, 2)


def _at(points: torch.Tensor, index: torch.Tensor) -> torch.Tensor:
    return torch.gather(points, 1, index[:, :, None, None].expand(-1, -1, *points.shape[2:]))


def _lowered(points: torch.Tensor, wrist: int, elbow: int) -> torch.Tensor:
    return points[:, :, wrist, 1] < points[:, :, elbow, 1] - LOWERED


def as_seen(points: torch.Tensor, avatar: torch.Tensor) -> torch.Tensor:
    """(B, STORED, 54, 3) to MOMENTS. A camera loses a resting hand; the avatar's is always there, so it is hidden."""
    index = torch.linspace(0, points.shape[1] - 1, MOMENTS).round().long().expand(len(points), -1)
    points = _at(points, index).clone()
    for wrist, elbow, hand in SIDES:
        hidden = avatar[:, None] & _lowered(points, wrist, elbow)
        points[:, :, hand : hand + HAND_POINTS] *= ~hidden[:, :, None, None]
    return points


def vary(points: torch.Tensor, avatar: torch.Tensor, strength: float = 1.0) -> torch.Tensor:
    """Another person making the same movement in front of another camera. The avatar is varied twice as much."""
    batch, steps = len(points), MOMENTS
    # Cut the ends, change the overall tempo and speed parts of it up or down.
    start, end = torch.rand(batch, 1) * 0.12, 1 - torch.rand(batch, 1) * 0.12
    path = torch.linspace(0, 1, steps)[None] ** torch.exp((torch.rand(batch, 1) - 0.5) * 0.7)
    path = (path + _drift(batch, steps, 1, 0.03)[:, :, 0]).clamp(0, 1)
    points = _at(points, ((start + (end - start) * path) * (points.shape[1] - 1)).round().long())
    lowered = [_lowered(points, wrist, elbow) for wrist, elbow, _ in SIDES]
    amount = torch.where(avatar, 1.0, 0.5) * strength
    out = points.clone()
    for wrist, elbow, first in SIDES:
        hand = points[:, :, first : first + HAND_POINTS]
        seen = (hand.abs().sum((2, 3)) > 0)[:, :, None, None]
        root = hand[:, :, :1]
        fingers = (hand - root)[:, :, 1:].reshape(batch, steps, 5, 4, 3)
        knuckle = fingers[:, :, :, :1]
        turn = _rotations(torch.randn(batch, 5, 3) * 8 * DEGREES * amount[:, None, None]).transpose(-1, -2)
        length = 1 + (torch.rand(batch, 1, 5, 1, 1) - 0.5) * 0.25 * amount[:, None, None, None, None]
        bent = (fingers - knuckle).permute(0, 2, 1, 3, 4).reshape(batch, 5, -1, 3) @ turn
        fingers = bent.reshape(batch, 5, steps, 4, 3).permute(0, 2, 1, 3, 4) * length + knuckle
        shape = torch.cat([torch.zeros_like(root), fingers.reshape(batch, steps, 20, 3)], 2)
        tilt = _rotations(torch.randn(batch, 3) * 14 * DEGREES * amount[:, None]).transpose(1, 2)
        shape = (shape.reshape(batch, -1, 3) @ tilt).reshape(batch, steps, HAND_POINTS, 3)
        shape = shape * (1 + (torch.rand(batch) - 0.5) * 0.3)[:, None, None, None]
        offset = torch.randn(batch, 1, 3) * torch.tensor([0.08, 0.09, 0.10]) + _drift(batch, steps, 3, 0.04)
        offset = offset * amount[:, None, None]
        reach = 1 + (torch.rand(batch, 1, 3) - 0.5) * 0.4 * amount[:, None, None]
        noise = torch.randn(batch, steps, HAND_POINTS, 3) * 0.008
        out[:, :, first : first + HAND_POINTS] = (shape + (root[:, :, 0] * reach + offset)[:, :, None] + noise) * seen
        out[:, :, wrist] = points[:, :, wrist] * reach + offset
        upper = 1 + (torch.rand(batch, 1, 3) - 0.5) * 0.3 * amount[:, None, None]
        out[:, :, elbow] = (points[:, :, elbow] * upper + 0.4 * offset
                            + torch.randn(batch, 1, 3) * 0.08 * amount[:, None, None])
    camera = _rotations(torch.randn(batch, 3) * torch.tensor([6.0, 10.0, 5.0]) * DEGREES).transpose(1, 2)
    out = (out.reshape(batch, -1, 3) @ camera).reshape(batch, steps, -1, 3)
    out = out * (1 + (torch.rand(batch) - 0.5) * 0.2)[:, None, None, None]
    out[:, :, :, 2] *= torch.where(torch.rand(batch) < 0.15, 0.3, 1.0)[:, None, None]  # little depth
    moment = torch.arange(steps)[None]
    for side, (_, _, first) in enumerate(SIDES):
        hidden = avatar[:, None] & (torch.rand(batch, 1) < 0.92) & lowered[side]
        lost = (torch.rand(batch, 1) * steps).long()  # the camera loses a hand for a few moments
        length = (torch.rand(batch, 1) * 7).long() * (torch.rand(batch, 1) < 0.35)
        hidden = hidden | ((moment >= lost) & (moment < lost + length))
        if side == 0:
            hidden = hidden | (torch.rand(batch, 1) < 0.1)
        out[:, :, first : first + HAND_POINTS] *= ~hidden[:, :, None, None]
    return out


class SignFeatures(nn.Module):
    """(B, MOMENTS, 54, 3) to finger directions, palm, position and speed of both hands."""

    SIZE = 2 * (3 * len(BONE_STARTS) + 3 + 15 + 3 + 3 + 3 + 3 + 1) + 4

    def __init__(self) -> None:
        super().__init__()
        self.register_buffer("starts", torch.tensor(BONE_STARTS), persistent=False)
        self.register_buffer("ends", torch.tensor(BONE_ENDS), persistent=False)
        self.register_buffer("tips", torch.tensor([4, 8, 12, 16, 20]), persistent=False)
        self.register_buffer("wide", torch.tensor([1.5, 1.5, 0.5]), persistent=False)  # depth is the least reliable
        self.register_buffer("narrow", torch.tensor([0.7, 0.7, 0.2]), persistent=False)

    @staticmethod
    def _unit(vectors: torch.Tensor) -> torch.Tensor:
        return vectors / (vectors.pow(2).sum(-1, keepdim=True).sqrt() + 1e-4)

    def forward(self, points: torch.Tensor) -> torch.Tensor:
        parts, visible = [], []
        for wrist, elbow, first in reversed(SIDES):
            hand = points[:, :, first : first + HAND_POINTS]
            seen = (hand.abs().sum((2, 3)) > 0).to(points.dtype).unsqueeze(-1)
            bones = self._unit(hand.index_select(2, self.ends) - hand.index_select(2, self.starts))
            a, b = hand[:, :, 5] - hand[:, :, 0], hand[:, :, 17] - hand[:, :, 0]
            palm = torch.stack([a[..., 1] * b[..., 2] - a[..., 2] * b[..., 1],
                                a[..., 2] * b[..., 0] - a[..., 0] * b[..., 2],
                                a[..., 0] * b[..., 1] - a[..., 1] * b[..., 0]], -1)
            tips = (hand.index_select(2, self.tips) - hand[:, :, :1]) * 2
            place = points[:, :, wrist] * self.wide
            speed = F.pad(place[:, 1:] - place[:, :-1], (0, 0, 0, 1)) * 4
            parts += [bones.flatten(2) * seen, self._unit(palm) * seen, tips.flatten(2) * seen,
                      hand[:, :, 9] * self.wide * seen, place, speed, points[:, :, elbow] * self.narrow, seen]
            visible.append(seen)
        both = visible[0] * visible[1]
        between = points[:, :, SIDES[1][2] + 9] - points[:, :, SIDES[0][2] + 9]
        return torch.cat([*parts, between * both, both], -1)


class FeatureDropout(nn.Dropout):
    """Loses the same features in all the moments of a sign. The random draw is also 32 times smaller."""

    def forward(self, x: torch.Tensor) -> torch.Tensor:
        if not self.training or self.p == 0:
            return x
        return x * ((torch.rand(len(x), 1, x.shape[2]) >= self.p).to(x.dtype) / (1 - self.p))


class SignEncoder(nn.Module):
    """A sign as a direction in space: the same sign by two people gives close directions.

    Half of the similarity comes from the whole sign and the other half from comparing each part of it, in order.
    Moments are mixed with a matrix (MLP-Mixer), much cheaper on a CPU than convolutions of the same quality.
    """

    def __init__(self, width: int = 160, size: int = 128, layers: int = 3, parts: int = 2, part_size: int = 64,
                 dropout: float = 0.15) -> None:
        super().__init__()
        self.parts = parts
        self.features = SignFeatures()
        self.enter = nn.Sequential(
            nn.Linear(SignFeatures.SIZE, width), nn.LayerNorm(width), nn.ReLU(), FeatureDropout(dropout))
        self.across_time = nn.ModuleList(nn.Sequential(
            nn.Linear(MOMENTS, 2 * MOMENTS), nn.ReLU(), nn.Linear(2 * MOMENTS, MOMENTS)) for _ in range(layers))
        self.across_width = nn.ModuleList(nn.Sequential(
            nn.LayerNorm(width), nn.Linear(width, 2 * width), nn.ReLU(), nn.Linear(2 * width, width)
        ) for _ in range(layers))
        self.norms = nn.ModuleList(nn.LayerNorm(width) for _ in range(layers))
        self.dropout = FeatureDropout(dropout)
        self.attention = nn.Linear(width, 4)
        self.leave = nn.Linear(4 * width, size)
        self.leave_part = nn.Linear(width, part_size)

    def whole_and_parts(self, points: torch.Tensor) -> tuple[torch.Tensor, torch.Tensor]:
        """(B, MOMENTS, 54, 3) to (B, size) and (B, parts, part_size), all of length 1."""
        with torch.no_grad():
            features = self.features(points)
        with torch.autocast("cpu", torch.bfloat16, enabled=self.training):
            x = self.enter(features)
            for norm, time, width in zip(self.norms, self.across_time, self.across_width):
                x = x + self.dropout(time(norm(x).transpose(1, 2)).transpose(1, 2))
                x = x + self.dropout(width(x))
            weights = self.attention(x).softmax(1)
            whole = self.leave((weights.transpose(1, 2) @ x).flatten(1))
            parts = self.leave_part(x.reshape(-1, self.parts, MOMENTS // self.parts, x.shape[2]).mean(2))
        return F.normalize(whole.float(), dim=-1), F.normalize(parts.float(), dim=-1)

    def forward(self, points: torch.Tensor) -> torch.Tensor:
        """One direction of length 1. The product of two of them is the mean of the two similarities."""
        whole, parts = self.whole_and_parts(points)
        return torch.cat([whole * 0.5**0.5, parts.flatten(1) * (0.5 / self.parts) ** 0.5], -1)


class SignMatcher(nn.Module):
    """(N, MOMENTS, 162) to the similarity, up to 1, with the closest example of every sign, and to the directions."""

    STEPS = 127  # the examples are stored as whole numbers from -127 to 127, a quarter of the size

    def __init__(self, encoders: Sequence[SignEncoder], examples: Sequence[torch.Tensor]) -> None:
        super().__init__()
        self.encoders = nn.ModuleList(encoders)
        # Signs with the same number of examples are together: finding the closest example of every sign reads the table
        # once, in order. Most signs have one example, and a few have many.
        order = sorted(range(len(examples)), key=lambda sign: len(examples[sign]))
        self.groups = [(count, len(list(signs))) for count, signs in groupby(len(examples[sign]) for sign in order)]
        self.register_buffer("place", torch.argsort(torch.tensor(order)))  # of each sign, after grouping them
        directions = torch.cat([examples[sign] for sign in order])
        largest = directions.abs().amax(1, keepdim=True).clamp_min(1e-6)
        self.register_buffer("examples", (directions / largest * self.STEPS).round().to(torch.int8))
        self.register_buffer("largest", largest / self.STEPS)

    def forward(self, frames: torch.Tensor) -> tuple[torch.Tensor, torch.Tensor]:
        directions = embed(self.encoders, frames.reshape(-1, MOMENTS, 54, 3))
        examples = self.examples.to(directions.dtype) * self.largest
        similarity, first, closest = directions @ examples.T, 0, []
        for count, signs in self.groups:
            closest.append(similarity[:, first : first + signs * count].reshape(-1, signs, count).amax(-1))
            first += signs * count
        return torch.cat(closest, 1)[:, self.place], directions


def embed(encoders: Sequence[nn.Module], points: torch.Tensor) -> torch.Tensor:
    """The encoders side by side. Their dot product is the mean of the similarities each one gives."""
    return torch.cat([encoder(points) for encoder in encoders], -1) / len(encoders) ** 0.5
