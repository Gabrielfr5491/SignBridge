"""Coordinates of many people signing in other sign languages, for the parts of the training that need many people.

The signs are not Libras signs, but how two people make the same sign, and how a conversation goes from one sign to
the next, is learned from them.

    # French Belgian Sign Language, whole conversations with the time of every sign: about 50 GB are read, 1.5 GB stay.
    python extract_foreign_signs.py lsfb lsfb_folder signs_folder
    # One sign per recording, in front of webcams and phones:
    python extract_foreign_signs.py swl MEDIAPIPE.zip ANNOTATIONS.zip swl.npz
    python extract_foreign_signs.py bim keypoints_258.zip metadata.zip bim.npz
    python extract_foreign_signs.py usl usl.zip usl.npz

LSFB-CONT (University of Namur, https://lsfb.info.unamur.be, CC BY-NC-SA 4.0): the shards of
huggingface.co/datasets/ppoitier/lsfb-cont, downloaded one at a time and deleted.
SWL-LSE (University of Vigo, https://zenodo.org/records/13691887, CC BY 4.0): Spanish Sign Language, health.
BIM-SIGN Pose (Malaysia, https://zenodo.org/records/21631884, CC BY-NC 4.0) and USL (Pakistan,
https://zenodo.org/records/24916763, CC BY 4.0). All of them publish coordinates; no video is used. They stay out of
Git (tools/data/ is ignored).
"""

from __future__ import annotations

import argparse
import csv
import io
import json
import pickle
import re
import subprocess
import tarfile
import zipfile
from pathlib import Path
from typing import Callable, Iterable

import numpy as np

from libras_sequence import mirror
from sign_matcher import HAND_POINTS

LSFB_URL = "https://huggingface.co/datasets/ppoitier/lsfb-cont/resolve/main/shards/annotated/shard_{:06d}.tar"
LSFB_SHARDS, LSFB_PICTURE = 8, (600, 480)
LITTLE_DEPTH = 0.3  # the depth guessed from a picture is much larger than the real one
HANDS = ((12, 4), (33, 5))  # first point and wrist, left and right
PICTURE_SHAPES = (3 / 4, 9 / 16, 1.0, 4 / 3, 3 / 2, 16 / 9)
Recording = tuple[np.ndarray, str, str]


def layout(arms: np.ndarray, left: np.ndarray, right: np.ndarray, depth: float = 1.0) -> np.ndarray:
    """(T, 12, 3) from shoulders to hips and (T, 21, 3) per hand, Y up, to the 162 values of the site.

    Shoulder width 1, origin between the shoulders and each hand hanging from its wrist. A hand of zeros was not seen.
    """
    flat = depth != 1.0
    centre = (arms[:, 0] + arms[:, 1]) / 2
    shoulders = arms[:, 0] - arms[:, 1]
    width = np.median(np.linalg.norm(shoulders[:, :2] if flat else shoulders, axis=1))
    body = (arms - centre[:, None]) / width
    body[:, :, 2] *= depth
    out = np.zeros((len(arms), 54, 3), np.float32)
    out[:, :12] = body
    for hand, (first, wrist) in zip((left, right), HANDS, strict=True):
        seen = np.abs(hand).sum((1, 2)) > 0
        out[seen, first : first + HAND_POINTS] = ((hand - hand[:, :1]) / width + body[:, None, wrist])[seen]
    return out.reshape(len(out), 162)


# LSFB

def lsfb_name(gloss: str) -> str:
    """"parler-2h+" and "parler" are the same sign; "(2-8)" is another handshape."""
    return re.sub(r"-[12]h", "", gloss.strip().lower().rstrip("+*")).rstrip("+*")


def _lsfb_recording(parts: dict[str, bytes]) -> tuple[np.ndarray, str, list] | None:
    """Every second frame (25 per second) and [first, last, sign or None] of the leading hand."""
    notes = {hand: json.loads(parts.get(f"annotations.{hand}_hand.json", b"[]")) for hand in ("left", "right")}
    if len(json.loads(parts.get("annotations.both_hands.json", b"[]"))) < 5:
        return None
    pose, left, right = (np.load(io.BytesIO(parts[f"pose.{name}.npy"]), allow_pickle=False)
                         for name in ("upper_pose", "left_hand", "right_hand"))
    count = min(len(pose), len(left), len(right))
    width, height = LSFB_PICTURE
    arms, left, right = (part[:count:2].astype(np.float32) * np.array([width, -height, -width], np.float32)
                         for part in (pose[:, 11:23], left, right))
    frames = layout(arms, left, right, LITTLE_DEPTH)
    if len(frames) <= 100:
        return None
    left_handed = len(notes["left"]) > len(notes["right"])
    signs = []
    for note in sorted(notes["left" if left_handed else "right"], key=lambda n: n["start_ms"]):
        name = lsfb_name(note["gloss"])
        named = note["sign_type"] == "lexical" and name not in ("", "gsign") and note.get("specifier") != "de"
        signs.append([round(note["start_ms"] / 40, 2), round(note["end_ms"] / 40, 2), name if named else None])
    return mirror(frames) if left_handed else frames, parts["signer.txt"].decode(), signs


def lsfb(downloads: Path, folder: Path) -> None:
    downloads.mkdir(parents=True, exist_ok=True)
    folder.mkdir(parents=True, exist_ok=True)
    stored, recordings, place = [], [], 0

    def keep(parts: dict[str, bytes]) -> None:
        nonlocal place
        if parts and (read := _lsfb_recording(parts)) is not None:
            frames, person, signs = read
            stored.append(frames.astype(np.float16))
            recordings.append({"person": f"LSFB {person}", "first": place, "last": place + len(frames) - 1, "signs": signs})
            place += len(frames)

    for number in range(LSFB_SHARDS):
        shard = downloads / f"{number}.tar"
        subprocess.run(["curl", "--fail", "--location", "--silent", "--retry", "8", "--retry-all-errors",
                        "--continue-at", "-", "--output", str(shard), LSFB_URL.format(number)], check=True)
        parts, last = {}, None
        with tarfile.open(shard) as archive:
            for member in archive:
                key, part = member.name.split(".", 1)
                if key != last:
                    keep(parts)
                    parts, last = {}, key
                if member.isfile():
                    parts[part] = archive.extractfile(member).read()
        keep(parts)
        shard.unlink()
        print(f"shard {number}: {len(recordings)} recordings so far", flush=True)
    np.save(folder / "lsfb.npy", np.concatenate(stored))
    (folder / "lsfb.json").write_text(json.dumps({"recordings": recordings}, ensure_ascii=False), encoding="utf-8")


# One sign per recording

class LandmarkPickle(pickle.Unpickler):
    """A downloaded pickle may hold MediaPipe's results, which become plain boxes, and nothing else that has code."""

    ALLOWED = frozenset({
        "mediapipe.tasks.python.vision.pose_landmarker", "mediapipe.tasks.python.vision.hand_landmarker",
        "mediapipe.tasks.python.components.containers.landmark", "mediapipe.tasks.python.components.containers.category",
        "mediapipe.framework.formats.landmark_pb2"})

    class Box:
        pass

    def find_class(self, module: str, name: str):
        if module in self.ALLOWED:
            return self.Box
        raise pickle.UnpicklingError(f"Refused {module}.{name}.")


def _points(landmarks: Iterable) -> np.ndarray:
    return np.array([[p.x, p.y, p.z] for p in landmarks], np.float32)


def swl_clip(data: bytes) -> np.ndarray | None:
    """World landmarks in metres. Each hand belongs to the nearest wrist of the picture."""
    flip = np.array([1, -1, -1], np.float32)
    arms, hands = [], ([], [])
    for frame in LandmarkPickle(io.BytesIO(data)).load():
        body = frame["pose"]
        if not body.pose_world_landmarks:
            continue
        picture = _points(body.pose_landmarks[0])[:, :2]
        found, nearest = [np.zeros((HAND_POINTS, 3), np.float32)] * 2, [np.inf, np.inf]
        for flat, world in zip(frame["hands"].hand_landmarks, frame["hands"].hand_world_landmarks):
            distance = np.linalg.norm(picture[[15, 16]] - _points(flat[:1])[0, :2], axis=1)
            side = int(distance.argmin())
            if distance[side] < nearest[side]:
                found[side], nearest[side] = _points(world) * flip, distance[side]
        arms.append(_points(body.pose_world_landmarks[0])[11:23] * flip)
        for side in (0, 1):
            hands[side].append(found[side])
    return layout(np.stack(arms), np.stack(hands[0]), np.stack(hands[1])) if len(arms) >= 8 else None


def swl(landmarks: Path, notes: Path) -> Iterable[Recording]:
    """Who signed is not published: takes less than an hour apart count as one person."""
    with zipfile.ZipFile(notes) as archive:
        rows = [line.split(",") for name in archive.namelist() if name.endswith(".csv")
                for line in archive.read(name).decode().split()]
    rows.sort(key=lambda row: (not row[0].isdigit(), int(row[0]) if row[0].isdigit() else 0))
    with zipfile.ZipFile(landmarks) as archive:
        stored, person, last = set(archive.namelist()), 0, -np.inf
        for take, sign in rows:
            if take.isdigit():
                seconds = int(take) / 1e6
                person += seconds - last > 3600
                last = seconds
            if (member := f"MEDIAPIPE/{take}.pkl") in stored:
                yield swl_clip(archive.read(member)), f"SWL {sign}", f"SWL {person if take.isdigit() else 'MODEL'}"


def _picture_clip(values: np.ndarray, shape: float) -> np.ndarray | None:
    """33 body points with visibility and two hands, as fractions of a picture ``shape`` times as wide as it is tall."""
    values = np.nan_to_num(values.astype(np.float32))
    body = values[:, :132].reshape(-1, 33, 4)[:, 11:23, :3]
    seen = np.abs(body).sum((1, 2)) > 0
    if seen.sum() < 8:
        return None
    size = np.array([shape, -1, -shape], np.float32)
    left, right = (values[seen, first : first + 63].reshape(-1, HAND_POINTS, 3) * size for first in (132, 195))
    return layout(body[seen] * size, left, right, LITTLE_DEPTH)


def picture_shape(clips: Iterable[np.ndarray]) -> float:
    """Neither set says it. With the right one a palm keeps its size while it turns in front of the camera."""
    clips, spread = list(clips), {}
    for shape in PICTURE_SHAPES:
        changes = []
        for clip in clips:
            for first in (132, 195):
                hand = clip[:, first : first + 63].reshape(-1, HAND_POINTS, 3)
                hand = hand[np.abs(hand).sum((1, 2)) > 0]
                if len(hand) >= 8:
                    sizes = np.linalg.norm((hand[:, [5, 9, 13, 17]] - hand[:, :1]) * [shape, 1, shape], axis=2)
                    changes.append((sizes.std(0) / sizes.mean(0)).mean())
        spread[shape] = np.mean(changes)
    return min(spread, key=spread.get)


def _pictures(rows: list[tuple[str, str, str]], read: Callable[[str], np.ndarray]) -> Iterable[Recording]:
    some = np.random.default_rng(0).permutation(len(rows))[:200]
    shape = picture_shape(read(rows[i][0]) for i in some)
    for member, sign, person in rows:
        yield _picture_clip(read(member), shape), sign, person


def bim(landmarks: Path, notes: Path) -> Iterable[Recording]:
    with zipfile.ZipFile(notes) as archive:
        table = list(csv.DictReader(io.StringIO(archive.read("metadata/manifest.csv").decode())))
    with zipfile.ZipFile(landmarks) as archive:
        stored = set(archive.namelist())
        rows = [(member, f"BIM {row['gloss']}", f"BIM {row['original_filename']}") for row in table
                if (member := f"keypoints_258/{row['gloss']}/{row['canonical_id']}.npy") in stored]
        yield from _pictures(rows, lambda member: np.load(io.BytesIO(archive.read(member)), allow_pickle=False))


def usl(landmarks: Path) -> Iterable[Recording]:
    with zipfile.ZipFile(landmarks) as archive:
        table = csv.DictReader(io.StringIO(archive.read("metadata.csv").decode("utf-8-sig")))
        rows = [(row["keypoints_file"], f"USL {row['label_roman']}", f"USL {row['clip_id']}") for row in table]
        yield from _pictures(rows, lambda member: np.loadtxt(
            io.StringIO(archive.read(member).decode()), delimiter=",", skiprows=1)[:, -258:])


def write(path: Path, recordings: Iterable[Recording]) -> None:
    kept = [recording for recording in recordings if recording[0] is not None]
    frames, signs, people = zip(*kept)
    np.savez_compressed(path, frames=np.concatenate(frames).astype(np.float16), ends=np.cumsum([len(f) for f in frames]),
                        sentences=np.array(signs), signers=np.array(people), foreign=np.array(True))
    print(f"{len(kept)} recordings, {len(set(signs))} signs, {len(set(people))} people")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("source", choices=("lsfb", "swl", "bim", "usl"))
    parser.add_argument("paths", type=Path, nargs="+")
    args = parser.parse_args()
    if args.source == "lsfb":
        lsfb(*args.paths)
    else:
        *files, output = args.paths
        write(output, {"swl": swl, "bim": bim, "usl": usl}[args.source](*files))


if __name__ == "__main__":
    main()
