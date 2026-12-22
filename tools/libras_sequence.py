"""Continuous Libras recognition: landmark stream -> ordered glosses, without pause-based cutting.

The network receives the 162-value frames already produced by ``SignFeatureLayout`` (.NET) and
``normalize_anatomical_frame`` (dataset_miner.py). Everything derived from them (hand shape
relative to the wrist, visibility, velocity) is computed inside the exported graph, so training
and serving cannot drift apart.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Sequence

import numpy as np
import torch
from torch import nn

from dataset_miner import FEATURES_PER_FRAME, rotation_matrix_euler_deg

FPS = 15
BLANK = 0
BLANK_TOKEN = "<blank>"
POSE_FLOATS = 36
HAND_FLOATS = 63
WRIST_OFFSETS = (12, 15)  # pose landmarks 15 (left) and 16 (right) inside the 162 layout
ELBOW_OFFSETS = (6, 9)  # pose landmarks 13 (left) and 14 (right)
HAND_OFFSETS = (POSE_FLOATS, POSE_FLOATS + HAND_FLOATS)


@dataclass(frozen=True)
class Clip:
    """One recording: (T, 162) frames at ``FPS`` and its glosses in signing order."""

    frames: np.ndarray
    glosses: tuple[str, ...]
    signer: str


def resample_to_fps(frames: np.ndarray, timestamps_ms: np.ndarray, fps: int = FPS) -> np.ndarray:
    """Uniform frame rate using the nearest observation; never blends a lost hand (zeros) into a seen one."""
    times = np.asarray(timestamps_ms, dtype=np.float64)
    if len(frames) != len(times) or len(times) == 0 or np.any(np.diff(times) <= 0):
        raise ValueError("Expected one strictly increasing timestamp per frame.")
    grid = np.arange(times[0], times[-1] + 1e-6, 1000.0 / fps)
    right = np.clip(np.searchsorted(times, grid), 0, len(times) - 1)
    left = np.maximum(right - 1, 0)
    nearest = np.where(np.abs(grid - times[left]) <= np.abs(times[right] - grid), left, right)
    return np.asarray(frames, dtype=np.float32)[nearest]


def _hand_visible(frame: np.ndarray, offset: int) -> bool:
    return bool(np.any(frame[offset : offset + HAND_FLOATS]))


def transition(before: np.ndarray, after: np.ndarray, count: int) -> np.ndarray:
    """Movement between two signs. A hand is interpolated only when both ends saw it."""
    if count <= 0:
        return np.empty((0, FEATURES_PER_FRAME), np.float32)
    steps = np.linspace(0, 1, count + 2, dtype=np.float32)[1:-1]
    steps = (steps * steps * (3 - 2 * steps))[:, None]
    out = before[None] * (1 - steps) + after[None] * steps
    for offset in HAND_OFFSETS:
        if _hand_visible(before, offset) and _hand_visible(after, offset):
            continue
        hand = slice(offset, offset + HAND_FLOATS)
        half = count // 2
        out[:half, hand] = before[hand]
        out[half:, hand] = after[hand]
    return out


def change_tempo(frames: np.ndarray, speed: float) -> np.ndarray:
    count = max(4, int(round(len(frames) / speed)))
    return frames[np.linspace(0, len(frames) - 1, count).round().astype(int)]


def active_span(frames: np.ndarray, margin: int = 1) -> np.ndarray:
    """Drop the resting ends of an isolated clip: hands lowered below the elbows or untracked."""
    wrists = np.stack([frames[:, o + 1] for o in WRIST_OFFSETS], axis=1)
    elbows = np.stack([frames[:, o + 1] for o in ELBOW_OFFSETS], axis=1)
    seen = np.stack([np.any(frames[:, o : o + HAND_FLOATS], axis=1) for o in HAND_OFFSETS], axis=1)
    active = np.flatnonzero(((wrists > elbows) & seen).any(axis=1))
    if len(active) < 4:
        return frames
    return frames[max(0, active[0] - margin) : active[-1] + 1 + margin]


def compose(clips: Sequence[Clip], rng: np.random.Generator, gap: tuple[int, int] = (2, 7)) -> Clip:
    """Join isolated clips of ONE signer with interpolated transitions, not hard cuts."""
    if not clips:
        raise ValueError("At least one clip is required.")
    if len({clip.signer for clip in clips}) != 1:
        raise ValueError("A composed sentence must come from a single signer.")
    parts: list[np.ndarray] = []
    glosses: list[str] = []
    for clip in clips:
        frames = active_span(clip.frames)
        if parts:
            parts.append(transition(parts[-1][-1], frames[0], int(rng.integers(gap[0], gap[1] + 1))))
        parts.append(frames)
        glosses.extend(clip.glosses)
    return Clip(np.concatenate(parts).astype(np.float32), tuple(glosses), clips[0].signer)


def with_rest(frames: np.ndarray, rng: np.random.Generator, longest: int = 90) -> np.ndarray:
    """Hold the first and last pose for up to ``longest`` frames: people wait before, after and between sentences."""
    before, after = (int(n) for n in rng.integers(0, longest + 1, 2))
    return np.concatenate([np.repeat(frames[:1], before, 0), frames, np.repeat(frames[-1:], after, 0)])


def augment(frames: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    """Camera angle, body size, tempo, jitter and short tracking losses. Never mirrors the signer."""
    out = change_tempo(frames, float(rng.uniform(0.75, 1.35)))
    seen = [np.any(out[:, o : o + HAND_FLOATS], axis=1) for o in HAND_OFFSETS]
    rotation = rotation_matrix_euler_deg(*(float(a) for a in rng.uniform((-8, -15, -6), (8, 15, 6))))
    out = (out.reshape(len(out), -1, 3) @ rotation.T * rng.uniform(0.88, 1.12)).reshape(len(out), -1)
    out = out + rng.normal(0, 0.006, out.shape)
    for offset, visible in zip(HAND_OFFSETS, seen):
        out[~visible, offset : offset + HAND_FLOATS] = 0
        if rng.random() < 0.3:
            length = int(rng.integers(1, 7))
            start = int(rng.integers(0, max(1, len(out) - length)))
            out[start : start + length, offset : offset + HAND_FLOATS] = 0
    return out.astype(np.float32)


FINGER_ENDS = tuple(joint for finger in range(5) for joint in range(1 + 4 * finger, 5 + 4 * finger))
FINGER_STARTS = tuple(end - 1 if (end - 1) % 4 else 0 for end in FINGER_ENDS)
HAND_FEATURES = 60 + 15 + 3 + 3 + 2 + 1  # bone directions, finger bending, palm normal, palm direction, wrist, visible
DERIVED_FEATURES = 2 * HAND_FEATURES + 2 + 2 * 2 * 2  # both hands, distance between wrists, wrist speeds


def _unit(vectors: torch.Tensor) -> torch.Tensor:
    return vectors / (vectors.pow(2).sum(-1, keepdim=True) + 1e-8).sqrt()


def _cross(a: torch.Tensor, b: torch.Tensor) -> torch.Tensor:
    return torch.stack([
        a[..., 1] * b[..., 2] - a[..., 2] * b[..., 1],
        a[..., 2] * b[..., 0] - a[..., 0] * b[..., 2],
        a[..., 0] * b[..., 1] - a[..., 1] * b[..., 0],
    ], -1)


class LandmarkFeatures(nn.Module):
    """162 raw values -> where the hands are and which way every finger bone points.

    Directions do not change with the size of the body or the hand. Wrist depth is left out: the camera
    estimates it badly.
    """

    def forward(self, frames: torch.Tensor) -> torch.Tensor:
        batch, time = frames.shape[0], frames.shape[1]
        parts, wrists = [], []
        for hand_offset, wrist_offset in zip(HAND_OFFSETS, WRIST_OFFSETS):
            raw = frames[:, :, hand_offset : hand_offset + HAND_FLOATS]
            visible = (raw.abs().sum(-1, keepdim=True) > 1e-5).to(frames.dtype)
            hand = raw.reshape(batch, time, HAND_FLOATS // 3, 3)
            bones = _unit(hand[:, :, FINGER_ENDS] - hand[:, :, FINGER_STARTS])
            fingers = bones.reshape(batch, time, 5, 4, 3)
            bending = (fingers[:, :, :, :1] * fingers[:, :, :, 1:]).sum(-1).reshape(batch, time, 15)
            palm = _unit(_cross(hand[:, :, 5] - hand[:, :, 0], hand[:, :, 17] - hand[:, :, 0]))
            pointing = _unit(hand[:, :, 9] - hand[:, :, 0])
            wrist = frames[:, :, wrist_offset : wrist_offset + 2]
            wrists.append(wrist)
            parts += [bones.reshape(batch, time, 60) * visible, bending * visible, palm * visible,
                      pointing * visible, wrist * visible * 1.5, visible]
        parts.append(wrists[0] - wrists[1])
        for step in (1, 3):
            for wrist in wrists:
                moved = wrist[:, step:] - wrist[:, :-step]
                parts.append(torch.cat([torch.zeros_like(wrist[:, :step]), moved], 1)[:, :time] * (6 / step))
        return torch.cat(parts, dim=-1)


class ResidualConv(nn.Module):
    def __init__(self, width: int, dilation: int, dropout: float) -> None:
        super().__init__()
        self.norm = nn.LayerNorm(width)
        self.conv = nn.Conv1d(width, width, 5, padding=2 * dilation, dilation=dilation, groups=width)
        self.mix = nn.Sequential(
            nn.Linear(width, 2 * width), nn.GELU(), nn.Dropout(dropout), nn.Linear(2 * width, width)
        )

    def forward(self, x: torch.Tensor, mask: torch.Tensor) -> torch.Tensor:
        hidden = self.norm(x) * mask
        return (x + self.mix(self.conv(hidden.transpose(1, 2)).transpose(1, 2))) * mask


class SequenceRecognizer(nn.Module):
    """Variable-length CTC recognizer. Convolutions keep it fast on a CPU server."""

    def __init__(self, classes: int, width: int = 128, dropout: float = 0.25) -> None:
        super().__init__()
        self.features = LandmarkFeatures()
        self.project = nn.Sequential(nn.Linear(DERIVED_FEATURES, width), nn.GELU(), nn.Dropout(0.3 if dropout else 0.0))
        self.blocks = nn.ModuleList(ResidualConv(width, d, dropout) for d in (1, 2, 4, 1, 2, 4))
        self.norm = nn.LayerNorm(width)
        self.head = nn.Linear(width, classes)

    def forward(self, frames: torch.Tensor, lengths: torch.Tensor | None = None) -> torch.Tensor:
        if lengths is None:
            mask = torch.ones_like(frames[:, :, :1])
        else:
            steps = torch.arange(frames.shape[1], device=frames.device)
            mask = (steps[None] < lengths[:, None]).to(frames.dtype)[:, :, None]
        x = self.project(self.features(frames)) * mask
        for block in self.blocks:
            x = block(x, mask)
        return self.head(self.norm(x)).log_softmax(-1)


def greedy_decode(
    log_probs: np.ndarray, vocabulary: Sequence[str], minimum: float = 0.0
) -> list[tuple[str, float]]:
    """Collapse repeats and blanks. Confidence is the peak probability of each emitted gloss."""
    result: list[tuple[str, float]] = []
    best = log_probs.argmax(-1)
    start = 0
    for end in range(1, len(best) + 1):
        if end < len(best) and best[end] == best[start]:
            continue
        if best[start] != BLANK:
            confidence = float(np.exp(log_probs[start:end, best[start]].max()))
            if confidence >= minimum:
                result.append((vocabulary[best[start]], confidence))
        start = end
    return result


def edit_distance(reference: Sequence[str], hypothesis: Sequence[str]) -> int:
    row = list(range(len(hypothesis) + 1))
    for i, expected in enumerate(reference, 1):
        following = [i]
        for j, proposed in enumerate(hypothesis, 1):
            following.append(min(row[j] + 1, following[-1] + 1, row[j - 1] + (expected != proposed)))
        row = following
    return row[-1]


def score(references: Sequence[Sequence[str]], hypotheses: Sequence[Sequence[str]]) -> dict[str, float | int]:
    """Gloss error rate (insertions + deletions + substitutions) and fully correct sentences."""
    if len(references) != len(hypotheses) or not references:
        raise ValueError("Need the same non-zero number of references and hypotheses.")
    errors = [edit_distance(r, h) for r, h in zip(references, hypotheses)]
    words = sum(map(len, references))
    return {
        "sentences": len(references),
        "glosses": words,
        "gloss_error_rate": sum(errors) / max(1, words),
        "exact_sentence_rate": sum(e == 0 for e in errors) / len(errors),
        "empty_hypotheses": sum(not h for h in hypotheses),
    }


def assert_disjoint_signers(**splits: Sequence[Clip]) -> None:
    owner: dict[str, str] = {}
    for name, clips in splits.items():
        for signer in {clip.signer for clip in clips}:
            if owner.setdefault(signer, name) != name:
                raise ValueError(f"Signer leakage between {owner[signer]} and {name}.")
