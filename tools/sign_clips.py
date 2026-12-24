"""Recordings of one sign each, from every source, ready to train on.

A recording keeps all its frames, with two spans: from raising to lowering the hands, and the sign itself, which
``sign_splitter.py`` finds. Training cuts anywhere between the two, because in a conversation the hands come from the
previous sign and leave for the next one.

    python sign_clips.py FOLDER splitter.pt minds.npz synae.npz signedu.npz world.npz signbank.npz --avatar signs.npz

writes FOLDER/<name>.npy and .json for each corpus. FOLDER/lsfb.npy and .json, whole conversations with the time of
every sign, come from ``extract_foreign_signs.py``.
"""

from __future__ import annotations

import argparse
import json
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable, Sequence

import numpy as np
import torch

from extract_signbank import sign_name
from libras_sequence import resting
from libras_vocabulary import avatar_signs, label_glosses, names_of_signs, one_name
from sign_matcher import AVATAR, SIDES, STORED, HAND_POINTS, LOWERED, leading_hand_right
from sign_splitter import SignSplitter, pieces, probabilities

AVATAR_SIZE = 0.85  # its arms are longer, relative to the shoulders, than people's
SIGNBANK = "SIGNBANK"
FOREIGN = "LSFB"
AROUND = 6  # frames of a conversation kept before and after each of its signs
HALF_SPEED = frozenset({"signbank"})  # corpora with 7 or 8 frames per second instead of 15


@dataclass(frozen=True)
class SignClips:
    streams: dict[str, np.ndarray]  # frames of each source, leading hand on the right
    sources: np.ndarray  # which one each clip is in
    raised: np.ndarray  # (N, 2) first and last frame of the clip
    itself: np.ndarray  # (N, 2) first and last frame of the sign, inside the clip
    signs: np.ndarray
    people: np.ndarray
    texts: np.ndarray  # the sentence the sign was cut out of, or nothing

    @property
    def always_visible(self) -> np.ndarray:
        """Sources whose hands are never lost, not even when they rest."""
        return np.isin(self.sources, [AVATAR.lower(), FOREIGN.lower()])

    @classmethod
    def load(cls, folder: Path, names: Sequence[str]) -> SignClips:
        streams, sources, raised, itself, signs, people, texts = {}, [], [], [], [], [], []
        for name in names:
            streams[name] = np.load(folder / f"{name}.npy", mmap_mode="r")
            for clip in _clips_of(json.loads((folder / f"{name}.json").read_text(encoding="utf-8"))):
                sources.append(name)
                raised.append(clip["raised"])
                itself.append(clip["itself"])
                signs.append(clip["sign"])
                people.append(clip["person"])
                texts.append(clip.get("text", ""))
        return cls(streams, np.array(sources), np.array(raised, float), np.array(itself, float),
                   np.array(signs), np.array(people), np.array(texts))

    def only(self, which: np.ndarray) -> SignClips:
        return SignClips(self.streams, *(values[which] for values in (
            self.sources, self.raised, self.itself, self.signs, self.people, self.texts)))

    def frames(self, clip: int) -> np.ndarray:
        """What was signed between raising and lowering the hands."""
        first, last = self.raised[clip].astype(int)
        return np.asarray(self.streams[self.sources[clip]][first : last + 1], np.float32)

    def points(self, index: np.ndarray, first: np.ndarray, last: np.ndarray) -> torch.Tensor:
        """(B, STORED, 54, 3): evenly spaced frames of each clip between two places of it."""
        out = np.empty((len(index), STORED, 162), np.float32)
        for row, (clip, a, b) in enumerate(zip(index, first, last, strict=True)):
            places = np.linspace(a, b, STORED).round().astype(int)
            out[row] = self.streams[self.sources[clip]][places[0] : places[-1] + 1][places - places[0]]
        return torch.from_numpy(out).view(len(index), STORED, 54, 3)

    def whole(self, index: np.ndarray) -> torch.Tensor:
        """From raising to lowering the hands."""
        return self.points(index, *self.raised[index].T)

    def tight(self, index: np.ndarray) -> torch.Tensor:
        """Only the sign, as when it is cut out of a conversation."""
        (low, high), (a, b) = self.raised[index].T, self.itself[index].T
        return self.points(index, np.maximum(low, a - 1), np.minimum(high, b + 1))

    def anywhere(self, index: np.ndarray, rng: np.random.Generator) -> torch.Tensor:
        """Half of them close to the sign, the others with any part of the hands' way there and back."""
        (low, high), (a, b) = self.raised[index].T, self.itself[index].T
        close = rng.random(len(index)) < 0.5
        u, v = rng.random((2, len(index)))
        return self.points(index, np.where(close, np.maximum(low, a - 2 * u), low + u * (a - low)),
                           np.where(close, np.minimum(high, b + 2 * v), high - v * (high - b)))


def _clips_of(source: dict) -> Iterable[dict]:
    yield from source.get("clips", ())
    for recording in source.get("recordings", ()):
        first, last = recording["first"], recording["last"]
        for a, b, name in recording["signs"]:
            if name and 2 <= b - a <= 100:
                a, b = first + a, first + b
                yield {"sign": f"{FOREIGN} {name}", "person": recording["person"], "itself": (a, min(last, b)),
                       "raised": (max(first, a - AROUND), min(last, b + AROUND))}


def corpus(path: Path, names: str = "sentences", people: str | None = "signers") -> Iterable[tuple[np.ndarray, str, str]]:
    with np.load(path, allow_pickle=False) as data:
        frames, ends, labels = data["frames"], data["ends"], data[names].tolist()
        signers = data[people].tolist() if people else [AVATAR] * len(ends)
    for start, end, label, signer in zip(np.r_[0, ends[:-1]], ends, labels, signers, strict=True):
        yield frames[start:end], label, signer


def libras_signs(path: Path) -> Iterable[tuple[np.ndarray, str, str]]:
    """The recordings of one sign in a corpus, under its name in the list."""
    known = names_of_signs()
    for frames, label, signer in corpus(path):
        if signer.startswith(SIGNBANK):
            yield frames, sign_name(label), signer
        elif len(glosses := (label,) if one_name(label) in known else label_glosses(label)) == 1:
            yield frames, glosses[0], signer


def avatar_movements(path: Path) -> Iterable[tuple[np.ndarray, str, str]]:
    """Each movement once, under the name the list has for it today."""
    signs, seen = avatar_signs(), set()
    for frames, name, signer in corpus(path, "names", None):
        if (sign := signs.get(name)) and sign not in seen:
            seen.add(sign)
            yield frames * np.float32(AVATAR_SIZE), sign, signer


def camera_view(frames: np.ndarray) -> np.ndarray:
    """The avatar's hands are always there. A camera would lose them when they rest."""
    points = frames.reshape(-1, 54, 3).copy()
    for wrist, elbow, hand in SIDES:
        points[points[:, wrist, 1] < points[:, elbow, 1] - LOWERED, hand : hand + HAND_POINTS] = 0
    return points.reshape(-1, 162)


def spans(frames: np.ndarray, splitter: SignSplitter, avatar: bool = False, repeat: int = 1
          ) -> tuple[tuple[int, int], tuple[float, float]] | None:
    """From raising to lowering the hands, and the sign itself. None when no hand is ever raised."""
    raised = np.flatnonzero(~resting(frames))
    if len(raised) < 4:
        return None
    first, last = max(0, int(raised[0]) - 1), min(len(frames) - 1, int(raised[-1]) + 1)
    seen = np.repeat(camera_view(frames) if avatar else frames, repeat, 0)
    found = [(a / repeat, b / repeat) for a, b in pieces(probabilities(splitter, seen), start=0.35)]
    found = [(a, b) for a, b in found if b > first and a < last]
    if found:
        a, b = max(first, found[0][0]), min(last, found[-1][1])
        if b - a >= 2:
            return (first, last), (round(a, 1), round(b, 1))
    fifth = 0.2 * (last - first)
    return (first, last), (round(first + fifth, 1), round(last - fifth, 1))


def pack(name: str, clips: Iterable[tuple[np.ndarray, str, str]], splitter: SignSplitter, folder: Path) -> None:
    stored, notes, place = [], [], 0
    for frames, sign, person in clips:
        frames = leading_hand_right(np.asarray(frames, np.float32))
        found = spans(frames, splitter, person == AVATAR, 2 if name in HALF_SPEED else 1)
        if found is None:
            continue
        (first, last), (a, b) = found
        notes.append({"sign": sign, "person": person, "raised": (place + first, place + last),
                      "itself": (round(place + a, 1), round(place + b, 1))})
        stored.append(frames.astype(np.float16))
        place += len(frames)
    folder.mkdir(parents=True, exist_ok=True)
    np.save(folder / f"{name}.npy", np.concatenate(stored))
    (folder / f"{name}.json").write_text(json.dumps({"clips": notes}, ensure_ascii=False), encoding="utf-8")
    print(f"{name}: {len(notes)} recordings, {len({n['sign'] for n in notes})} signs, "
          f"{len({n['person'] for n in notes})} people", flush=True)


def restore_splitter(path: Path) -> SignSplitter:
    saved = torch.load(path, weights_only=True)
    splitter = SignSplitter(**saved["size"])
    splitter.load_state_dict(saved["state"])
    return splitter.eval()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", type=Path)
    parser.add_argument("splitter", type=Path)
    parser.add_argument("corpora", type=Path, nargs="*")
    parser.add_argument("--avatar", type=Path)
    args = parser.parse_args()
    torch.set_num_threads(1)
    splitter = restore_splitter(args.splitter)
    if args.avatar:
        pack("avatar", avatar_movements(args.avatar), splitter, args.folder)
    for path in args.corpora:
        with np.load(path, allow_pickle=False) as data:
            foreign = "foreign" in data
        pack(path.stem, corpus(path) if foreign else libras_signs(path), splitter, args.folder)


if __name__ == "__main__":
    main()
