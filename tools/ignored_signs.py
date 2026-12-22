"""Signs the recognizer must stay silent on: everything it was not taught.

    python ignored_signs.py data/uece/world.npz data/avatar/signs.npz data/ignored.npz --people data/minds

Most come from the VLibras avatar (extract_avatar_landmarks.py), varied so that they look like many people. Real
recordings of other signs can be added as one .npz per clip, with ``frames``, ``times`` and ``word``. Avatar signs
that move like a known sign are left out: "lâmpada" and "luz" are the same sign, and hiding one hides the other.
"""

from __future__ import annotations

import argparse
import json
import re
import unicodedata
from dataclasses import dataclass
from pathlib import Path

import numpy as np

from dataset_miner import rotation_matrix_euler_deg
from libras_sequence import FINGER_ENDS, FINGER_STARTS, Clip, active_span, augment, compose, resample_to_fps

AVATAR_SCALE = 0.85  # its arms are longer than a person's, relative to the shoulders
WRIST_DROP = 0.25  # its hands sit this much higher, in shoulder widths
SAME_SIGN = 12.0  # distance under which two avatar signs are treated as one movement
SYNONYMS = frozenset({"E_MAIL", "1", "2", "5", "7", "10", "MODIFICAR", "MUDAR", "TROCAR"})
POINTS = 54


def mirror(frames: np.ndarray) -> np.ndarray:
    """The same sign made by a left-handed person."""
    points = frames.reshape(len(frames), POINTS, 3) * np.array([-1, 1, 1], np.float32)
    order = [i ^ 1 for i in range(12)] + list(range(33, 54)) + list(range(12, 33))
    return points[:, order].reshape(len(frames), -1)


def _drift(rng: np.random.Generator, count: int, scale: float, shape: tuple[int, ...]) -> np.ndarray:
    keys = max(2, count // 8 + 2)
    values = rng.normal(0, scale, (keys, *shape))
    at = np.linspace(0, keys - 1, count)
    left = np.minimum(at.astype(int), keys - 2)
    share = (at - left).reshape(-1, *[1] * len(shape))
    return values[left] * (1 - share) + values[left + 1] * share


def vary_avatar(frames: np.ndarray, rng: np.random.Generator) -> np.ndarray:
    """One avatar, many bodies: reach, hand size, wrist angle, finger spread, tempo, and resting hands out of view."""
    if rng.random() < 0.5:
        frames = mirror(frames)
    points, count = frames.reshape(len(frames), POINTS, 3).copy(), len(frames)
    for wrist, elbow, start in zip((4, 5), (2, 3), (12, 33)):
        resting = points[:, wrist, 1] < points[:, elbow, 1] - 0.15
        shift = rng.normal(0, (0.09, 0.10, 0.10)) + _drift(rng, count, 0.04, (3,))
        base = points[:, start : start + 1].copy()
        hand = (points[:, start : start + 21] - base) * rng.uniform(0.75, 1.1)
        hand = hand @ rotation_matrix_euler_deg(*rng.normal(0, 14, 3)).T
        for finger in range(1, 21, 4):
            knuckle = hand[:, finger : finger + 1].copy()
            turn = rotation_matrix_euler_deg(*rng.normal(0, 8, 3))
            hand[:, finger : finger + 4] = (hand[:, finger : finger + 4] - knuckle) @ turn.T * rng.uniform(0.85, 1.12) + knuckle
        base[:, :, 1] -= WRIST_DROP
        base = base * (rng.uniform(0.8, 1.2), rng.uniform(0.8, 1.15), 1) + shift[:, None]
        points[:, start : start + 21] = hand + _drift(rng, count, 0.012, (21, 3)) + base
        points[:, wrist] = base[:, 0]
        points[:, elbow] = points[:, elbow] * rng.uniform(0.8, 1.05, 3) + rng.normal(0, (0.10, 0.15, 0.12)) + 0.4 * shift
        if rng.random() < 0.85:
            points[resting, start : start + 21] = 0
    pace = np.linspace(0, 1, max(6, int(count * rng.uniform(0.5, 1.05)))) ** rng.uniform(0.75, 1.33)
    return augment(points.reshape(count, -1)[(pace * (count - 1)).round().astype(int)].astype(np.float32), rng)


@dataclass(frozen=True)
class IgnoredSigns:
    avatar: list[np.ndarray]
    people: list[np.ndarray]

    @staticmethod
    def load(path: Path) -> "IgnoredSigns":
        with np.load(path, allow_pickle=False) as data:
            clips = np.split(data["frames"], data["ends"][:-1])
            real = data["people"].tolist()
        return IgnoredSigns([c for c, r in zip(clips, real) if not r], [c for c, r in zip(clips, real) if r])

    def sample(self, rng: np.random.Generator) -> Clip:
        """One to three unknown signs in a row, with nothing to recognize."""
        count = int(rng.integers(1, 4))
        if self.people and rng.random() < 0.35:
            signs = [self.people[i] for i in rng.integers(0, len(self.people), count)]
        else:
            signs = [vary_avatar(self.avatar[i], rng) for i in rng.integers(0, len(self.avatar), count)]
        signs = [mirror(s) if rng.random() < 0.3 else s for s in signs]
        return Clip(compose([Clip(s, (), "ignored") for s in signs], rng).frames, (), "ignored")


def plain(name: str) -> str:
    letters = "".join(c for c in unicodedata.normalize("NFKD", name.casefold()) if not unicodedata.combining(c))
    return re.sub(r"[^A-Z0-9&]+", "_", letters.upper()).strip("_")


def movement(frames: np.ndarray, steps: int = 20) -> np.ndarray:
    """What makes a sign that sign: hand place, finger bone directions and bending, palm."""
    points = frames.reshape(len(frames), POINTS, 3)[np.linspace(0, len(frames) - 1, steps).round().astype(int)]
    parts = []

    def unit(v: np.ndarray) -> np.ndarray:
        return v / (np.linalg.norm(v, axis=-1, keepdims=True) + 1e-6)

    for wrist, elbow, start in zip((5, 4), (3, 2), (33, 12)):
        hand = points[:, start : start + 21]
        seen = (np.any(hand, axis=(1, 2)) & (points[:, wrist, 1] > points[:, elbow, 1] - 0.15))[:, None]
        bones = unit(hand[:, FINGER_ENDS, :] - hand[:, FINGER_STARTS, :])
        fingers = bones.reshape(steps, 5, 4, 3)
        bending = (fingers[:, :, :1] * fingers[:, :, 1:]).sum(-1).reshape(steps, 15)
        palm = np.c_[unit(np.cross(hand[:, 5] - hand[:, 0], hand[:, 17] - hand[:, 0])), unit(hand[:, 9] - hand[:, 0])]
        parts += [1.5 * points[:, wrist, :2] * seen, seen, bones.reshape(steps, 60) * seen / 20**0.5,
                  bending * seen / 15**0.5, 0.5 * palm * seen]
    return np.concatenate(parts, 1)


def distances(one: np.ndarray, many: np.ndarray) -> np.ndarray:
    """Dynamic time warping between one movement and each of the others."""
    cost = ((many[:, :, None] - one[None, None]) ** 2).sum(-1)
    total = np.full((len(many), cost.shape[1] + 1, cost.shape[2] + 1), 1e9)
    total[:, 0, 0] = 0
    for i in range(1, total.shape[1]):
        for j in range(1, total.shape[2]):
            before = np.minimum(np.minimum(total[:, i - 1, j], total[:, i, j - 1]) + 0.05, total[:, i - 1, j - 1])
            total[:, i, j] = cost[:, i - 1, j - 1] + before
    return total[:, -1, -1]


def main() -> None:
    from train_libras_sequence import load_corpus

    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("corpus", type=Path)
    parser.add_argument("avatar", type=Path)
    parser.add_argument("out", type=Path)
    parser.add_argument("--people", type=Path, help="Folder of real clips of other signs.")
    parser.add_argument("--count", type=int, default=5000)
    args = parser.parse_args()
    known = {gloss for clip in load_corpus(args.corpus) for gloss in clip.glosses}
    known |= {g.rstrip("S") for g in known} | {g + "S" for g in known} | SYNONYMS
    with np.load(args.avatar, allow_pickle=False) as data:
        names = [plain(name) for name in data["names"].tolist()]
        clips = [active_span(c * np.float32(AVATAR_SCALE)) for c in np.split(data["frames"], data["ends"][:-1])]
    taught = np.stack([movement(c) for name, c in zip(names, clips) if name.split("&")[0] in known])
    other = [i for i, name in enumerate(names) if name.split("&")[0] not in known and not known & set(name.split("_"))]
    picked = np.random.default_rng(1).choice(other, min(args.count, len(other)), replace=False)
    kept = [clips[i] for i in picked if distances(movement(clips[i]), taught).min() >= SAME_SIGN]
    real = []
    for file in sorted(args.people.glob("*.npz")) if args.people else []:
        with np.load(file, allow_pickle=False) as data:
            if plain(str(data["word"])) not in known and len(data["frames"]) > 8:
                real.append(active_span(resample_to_fps(data["frames"], data["times"])))
    every = [*kept, *real]
    np.savez_compressed(args.out, frames=np.concatenate(every).astype(np.float32), ends=np.cumsum([len(c) for c in every]),
                        people=np.array([False] * len(kept) + [True] * len(real)))
    print(json.dumps({"avatar": len(kept), "same_as_known": len(picked) - len(kept), "people": len(real)}))


if __name__ == "__main__":
    main()
