"""Coordinates of people spelling with one hand, from open sets, for train_letter_reader.py.

    # Spanish Sign Language: 3,000 words spelled by about 50 people. The coordinates are published (2.7 GB).
    python extract_spelling.py spanish RAW_KPS.zip spelling_folder
    # Letters that American Sign Language shares with Libras, one hand per picture:
    python extract_spelling.py pictures asl_now_folder spelling_folder
    # The alphabet of Libras by one person, a video per letter (A.mp4, B.mp4...):
    python extract_spelling.py alphabet videos_folder holistic_landmarker.task spelling_folder

LSE-FS-UVigo (University of Vigo, https://zenodo.org/records/15797079, CC BY 4.0). ASL Now (MIT): the files with one hand
of huggingface.co/datasets/sid220/asl-now-fingerspelling. Synae (IFCE, https://zenodo.org/records/20724677, CC BY 4.0):
the videos whose name is one letter. Only coordinates are kept, and they stay out of Git (tools/data/ is ignored).
"""

from __future__ import annotations

import argparse
import json
import re
import zipfile
from concurrent.futures import ProcessPoolExecutor
from functools import partial
from pathlib import Path

import numpy as np

from extract_uece_landmarks import extract_video
from letter_reader import INDEX, LITTLE, MIDDLE, RIGHT_HAND
from libras_sequence import resample_to_fps
from spelled_clips import PICTURES, Letter, alphabet_of, heights, letters_of, mirrored, save_letters

# Of each part of the Spanish set, which has no pictures: found by the proportions of the faces.
PICTURE_SHAPES = {"donaciones": 4 / 3, "esaude": 16 / 9, "urxencias": 1.0, "lex40": 16 / 9}
SPEEDS = {"donaciones": 30, "esaude": 25, "urxencias": 25, "lex40": 50}  # frames per second
SPANISH_LETTERS = "ABCDEFGHIJKLMNOPQRSTUVWXYZÑ"
POSE = slice(11, 23)  # of the 33 points of MediaPipe: from the shoulders to the thumbs
SAME_IN_AMERICA = "ABCDEILORSUVWY"
PALM = 0.33  # of a hand, when the shoulders are 1 apart


def spanish_word(label: str) -> str:
    """Its letters, or nothing when it has digits or signs, which are not spelled with letters."""
    word = label.upper().replace("Í", "I").replace("É", "E").replace(" ", "")
    return "" if label.startswith("NOT FOUND") or set(word) - set(SPANISH_LETTERS) else word


def _points(part: dict | None, count: int) -> np.ndarray:
    seen = (part or {}).get("keypoints") or []
    if len(seen) != count:
        return np.full((count, 3), np.nan, np.float32)
    return np.array([[np.nan if point[axis] is None else point[axis] for axis in "xyz"] for point in seen], np.float32)


def spanish_frames(recording: dict) -> np.ndarray:
    """(T, 54, 3) as MediaPipe says them, with NaN for what was not seen."""
    return np.stack([np.concatenate([_points(frame.get("pose"), 33)[POSE], _points(frame.get("left_hand"), 21),
                                     _points(frame.get("right_hand"), 21)]) for frame in recording["frames"]])


def as_on_the_site(seen: np.ndarray, picture: float) -> np.ndarray | None:
    """Shoulder width 1, origin between the shoulders, Y up, and the hand that spells on the right."""
    points = seen * np.array([picture, -1, -picture], np.float32)
    left, right = points[:, 0, :2], points[:, 1, :2]
    width = np.nanmedian(np.linalg.norm(left - right, axis=1))
    if not width >= 0.05:
        return None
    points[..., :2] -= np.nanmedian((left + right) / 2, 0)
    points = np.nan_to_num(points / width)
    left_height, right_height = heights(points)
    return mirrored(points) if left_height > right_height else points


def spanish(archive: Path, folder: Path) -> None:
    clips, words, people, sets, speeds = [], [], [], [], []
    with zipfile.ZipFile(archive) as files:
        for name in sorted(name for name in files.namelist() if name.endswith(".json")):
            recording = json.loads(files.read(name))
            source, person, part = Path(name).stem.split("_")[:3]
            word = spanish_word(recording["metadata"]["label"] or "")
            points = as_on_the_site(spanish_frames(recording), PICTURE_SHAPES[source]) if word and recording["frames"] else None
            if points is not None:
                clips.append(points.reshape(len(points), -1).astype(np.float32))
                words.append(word)
                people.append(f"{person}@{source}")
                sets.append(part)
                speeds.append(SPEEDS[source])
    write_spanish(folder, clips, words, people, sets, speeds)


def write_spanish(folder: Path, clips: list, words: list, people: list, sets: list, speeds: list) -> None:
    folder.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(folder / "spanish.npz", frames=np.concatenate(clips), ends=np.cumsum([len(clip) for clip in clips]),
                        words=np.array(words), people=np.array(people), sets=np.array(sets), speeds=np.array(speeds))
    print(f"{len(words)} words, {len(set(people))} people")


def hand_of_picture(points: np.ndarray, picture: float) -> np.ndarray:
    """(21, 3) of a picture, as a right hand of the usual size, with its wrist in the origin."""
    hand = points * np.array([1, -1, -1], np.float32)
    first, last = hand[INDEX] - hand[0], hand[LITTLE] - hand[0]
    side = -1 if first[0] * last[1] - first[1] * last[0] < 0 else 1
    hand = hand * np.array([side * picture, 1, picture], np.float32)
    hand = hand - hand[:1]
    palm = max(np.linalg.norm(hand[MIDDLE, :2]), np.linalg.norm(hand[INDEX]), 1e-4)
    return (hand * PALM / palm).astype(np.float32)


def pictures(source: Path, folder: Path) -> None:
    rng = np.random.default_rng(1)
    pool: dict[str, dict[str, list[Letter]]] = {letter: {PICTURES: []} for letter in SAME_IN_AMERICA}
    for path in sorted(source.glob("*.json")):
        letter, seen = path.stem.split("_")[0], json.loads(path.read_text(encoding="utf-8"))
        if letter in pool and len(seen) == 21:
            points = np.array([[point[axis] for axis in "xyz"] for point in seen], np.float32)
            hand = hand_of_picture(points, 4 / 3 if rng.random() < 0.5 else 16 / 9)  # the set does not say its shape
            pool[letter][PICTURES].append(Letter(hand[None], np.zeros(3, np.float32), False))
    folder.mkdir(parents=True, exist_ok=True)
    save_letters(folder / "pictures.npz", pool)
    print({letter: len(people[PICTURES]) for letter, people in pool.items()})


def _alone(video: Path, model: Path) -> tuple[str, np.ndarray]:
    frames, times = extract_video(video, model)
    return letters_of(video.stem), resample_to_fps(frames, times).reshape(-1, 54, 3)[:, RIGHT_HAND:]


def alphabet(videos: Path, model: Path, folder: Path, person: str, workers: int) -> None:
    files = sorted(video for video in videos.rglob("*.mp4") if re.fullmatch("[A-ZÇ]", video.stem.upper()))
    with ProcessPoolExecutor(workers) as pool:
        clips = dict(pool.map(partial(_alone, model=model), files))
    folder.mkdir(parents=True, exist_ok=True)
    save_letters(folder / "alphabet.npz", {letter: {person: made} for letter, made in alphabet_of(clips).items()})
    print(f"{len(clips)} letters of {person}")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    command = commands.add_parser("spanish")
    command.add_argument("archive", type=Path)
    command.add_argument("folder", type=Path)
    command = commands.add_parser("pictures")
    command.add_argument("source", type=Path)
    command.add_argument("folder", type=Path)
    command = commands.add_parser("alphabet")
    command.add_argument("videos", type=Path)
    command.add_argument("model", type=Path)
    command.add_argument("folder", type=Path)
    command.add_argument("--person", default="SYNAE")
    command.add_argument("--workers", type=int, default=4)
    args = parser.parse_args()
    if args.command == "spanish":
        spanish(args.archive, args.folder)
    elif args.command == "pictures":
        pictures(args.source, args.folder)
    else:
        alphabet(args.videos, args.model, args.folder, args.person, args.workers)


if __name__ == "__main__":
    main()
