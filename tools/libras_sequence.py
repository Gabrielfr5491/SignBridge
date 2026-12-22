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
POSE_POINTS = 6  # shoulders, elbows and wrists; pose finger points duplicate the hands
DERIVED_FEATURES = 2 * (POSE_POINTS * 3 + 2 * (HAND_FLOATS + 1))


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
    active = np.flatnonzero(~resting(frames))
    if len(active) < 4:
        return frames
    return frames[max(0, active[0] - margin) : active[-1] + 1 + margin]


def join(clips: Sequence[Clip], rng: np.random.Generator, gap: tuple[int, int] = (2, 7),
         pause_share: float = 0.0) -> tuple[np.ndarray, list[int]]:
    """One stream out of isolated clips, and the frame where the signing of each one ends.

    Joints are interpolated movement, not hard cuts. In ``pause_share`` of them the hands first come down for 0.5
    to 2 seconds, as people do between two turns of a conversation.
    """
    if not clips:
        raise ValueError("At least one clip is required.")
    parts: list[np.ndarray] = []
    ends: list[int] = []
    for clip in clips:
        frames = active_span(clip.frames)
        if parts and rng.random() < pause_share:
            parts += [transition(parts[-1][-1], clip.frames[0], 5), np.repeat(clip.frames[:1], int(rng.integers(8, 31)), 0)]
        if parts:
            parts.append(transition(parts[-1][-1], frames[0], int(rng.integers(gap[0], gap[1] + 1))))
        parts.append(frames)
        ends.append(sum(map(len, parts)))
    return np.concatenate(parts).astype(np.float32), ends


def compose(clips: Sequence[Clip], rng: np.random.Generator, pause_share: float = 0.0, same_signer: bool = True) -> Clip:
    if same_signer and len({clip.signer for clip in clips}) > 1:
        raise ValueError("A composed sentence must come from a single signer.")
    frames, _ = join(clips, rng, pause_share=pause_share)
    return Clip(frames, tuple(g for clip in clips for g in clip.glosses), " + ".join(sorted({c.signer for c in clips})))


def raised_hands(frames: np.ndarray) -> np.ndarray:
    """(T, 2) left and right: the camera sees the hand and it is above its elbow."""
    wrists = np.stack([frames[:, o + 1] for o in WRIST_OFFSETS], axis=1)
    elbows = np.stack([frames[:, o + 1] for o in ELBOW_OFFSETS], axis=1)
    seen = np.stack([np.any(frames[:, o : o + HAND_FLOATS], axis=1) for o in HAND_OFFSETS], axis=1)
    return (wrists > elbows) & seen


def resting(frames: np.ndarray) -> np.ndarray:
    """Frames in which neither hand is raised."""
    return ~raised_hands(frames).any(axis=1)


def mirror(frames: np.ndarray) -> np.ndarray:
    """The same signing as a left-handed person does it: sides swapped and X reversed."""
    points = frames.reshape(len(frames), -1, 3)
    pose = points[:, :12].reshape(len(frames), 6, 2, 3)[:, :, ::-1].reshape(len(frames), 12, 3)
    swapped = np.concatenate([pose, points[:, 33:], points[:, 12:33]], axis=1) * np.array([-1, 1, 1], np.float32)
    return swapped.reshape(len(frames), -1).astype(np.float32)


def with_rest(frames: np.ndarray, rng: np.random.Generator, longest: int = 90) -> np.ndarray:
    """Hold the first and last pose for up to ``longest`` frames: people wait before, after and between sentences."""
    before, after = (int(n) for n in rng.integers(0, longest + 1, 2))
    return np.concatenate([np.repeat(frames[:1], before, 0), frames, np.repeat(frames[-1:], after, 0)])


def vary_body(frames: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    """Another person's arms and hands doing the same signs: arm lengths, finger lengths and hand tilt."""
    points = frames.reshape(len(frames), -1, 3).copy()
    for side, hand in enumerate((12, 33)):  # pose points alternate left and right; hands follow the pose
        shoulder, elbow, wrist = side, 2 + side, 4 + side
        upper, lower = (float(rng.uniform(0.9, 1.1)) for _ in range(2))
        new_elbow = points[:, shoulder] + (points[:, elbow] - points[:, shoulder]) * upper
        new_wrist = new_elbow + (points[:, wrist] - points[:, elbow]) * lower + rng.normal(0, 0.03, 3)
        moved = new_wrist - points[:, wrist]
        points[:, elbow], points[:, wrist] = new_elbow, new_wrist
        points[:, 6 + side : 12 : 2] += moved[:, None]
        seen = np.any(points[:, hand : hand + 21], axis=(1, 2))
        shape = points[:, hand : hand + 21] - points[:, hand : hand + 1]
        lengths = np.r_[1.0, np.repeat(rng.uniform(0.9, 1.1, 5), 4)][:, None]
        tilt = rotation_matrix_euler_deg(*(float(a) for a in rng.uniform(-10, 10, 3)))
        varied = (shape * lengths) @ tilt.T + points[:, hand : hand + 1]
        points[seen, hand : hand + 21] = varied[seen]
    return points.reshape(len(frames), -1).astype(np.float32)


def augment(frames: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    """Camera angle, body, tempo, jitter and short tracking losses. Never mirrors the signer."""
    out = change_tempo(vary_body(frames, rng), float(rng.uniform(0.75, 1.35)))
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


class LandmarkFeatures(nn.Module):
    """162 raw values -> pose, wrist-relative hand shape, visibility and their velocities."""

    def forward(self, frames: torch.Tensor) -> torch.Tensor:
        parts = [frames[:, :, : POSE_POINTS * 3]]
        for offset in HAND_OFFSETS:
            hand = frames[:, :, offset : offset + HAND_FLOATS]
            visible = (hand.abs().sum(-1, keepdim=True) > 1e-5).to(frames.dtype)
            shape = hand - hand[:, :, :3].repeat(1, 1, HAND_FLOATS // 3)
            palm = shape[:, :, 27:30].pow(2).sum(-1, keepdim=True).add(1e-8).sqrt()
            parts += [(shape / palm.clamp(min=1e-3)).clamp(-4, 4) * visible, visible]
        static = torch.cat(parts, dim=-1)
        velocity = torch.cat([torch.zeros_like(static[:, :1]), static[:, 1:] - static[:, :-1]], dim=1)
        return torch.cat([static, velocity * 4], dim=-1)


class Dropout(nn.Dropout):
    """Same as ``nn.Dropout``, whose CPU random draw took a fifth of the training time."""

    def forward(self, x: torch.Tensor) -> torch.Tensor:
        if not self.training or self.p == 0:
            return x
        kept = torch.empty(x.shape, dtype=torch.float32).uniform_() >= self.p
        return x * kept.to(x.dtype).div_(1 - self.p)


class ResidualConv(nn.Module):
    def __init__(self, width: int, dilation: int, dropout: float) -> None:
        super().__init__()
        self.norm = nn.LayerNorm(width)
        self.conv = nn.Conv1d(width, width, 5, padding=2 * dilation, dilation=dilation, groups=width)
        self.mix = nn.Sequential(
            nn.Linear(width, 2 * width), nn.GELU(), Dropout(dropout), nn.Linear(2 * width, width)
        )

    def forward(self, x: torch.Tensor, mask: torch.Tensor) -> torch.Tensor:
        hidden = (self.norm(x) * mask).transpose(1, 2)
        if torch.is_autocast_enabled("cpu"):
            with torch.autocast("cpu", enabled=False):  # depthwise convolutions are slower in half precision
                hidden = self.conv(hidden.float())
        else:
            hidden = self.conv(hidden)
        return (x + self.mix(hidden.transpose(1, 2))) * mask


class SequenceRecognizer(nn.Module):
    """Variable-length CTC recognizer. Convolutions keep it fast on a CPU server."""

    def __init__(self, classes: int, width: int = 128, dropout: float = 0.25) -> None:
        super().__init__()
        self.features = LandmarkFeatures()
        self.project = nn.Sequential(nn.Linear(DERIVED_FEATURES, width), nn.GELU(), Dropout(dropout))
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
        return self.head(self.norm(x)).float().log_softmax(-1)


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
