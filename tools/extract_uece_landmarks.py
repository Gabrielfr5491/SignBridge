"""Extract world landmarks from the LIBRAS-EQT-UECE videos with the same MediaPipe model as the browser.

    python extract_uece_landmarks.py "Libras-EQT-UECE (RGB).zip" holistic_landmarker.task out_dir
    python extract_uece_landmarks.py --pack out_dir corpus.npz

Videos are read from the archive one at a time and never written next to the results. Only coordinates
are kept, at about 15 frames per second. Re-running skips finished recordings. Data is CC BY-NC 4.0:
keep it out of Git (tools/data/ is ignored).
"""

from __future__ import annotations

import argparse
import hashlib
import math
import tempfile
import zipfile
from concurrent.futures import ProcessPoolExecutor
from functools import partial
from pathlib import Path

import numpy as np

from dataset_miner import MIN_SHOULDER_SPAN_METERS, convert_mediapipe_to_gltf, normalize_anatomical_frame
from libras_sequence import FPS, resample_to_fps
from uece_sentences import sentence_from_folder

LONG_SIDE = 640


def _points(landmarks) -> np.ndarray:
    return np.asarray([[p.x, p.y, p.z] for p in landmarks], dtype=np.float32)


def output_name(member: str) -> str:
    return hashlib.sha256(member.encode("utf-8")).hexdigest()[:20] + ".npz"


def by_repetition(members: list[str]) -> list[str]:
    """First take of every person and sentence, then every second take: an interrupted run stays balanced."""
    takes: dict[str, int] = {}
    ranked = []
    for member in sorted(members):
        folder = member.rsplit("/", 1)[0]
        takes[folder] = takes.get(folder, -1) + 1
        ranked.append((takes[folder], member))
    return [member for _, member in sorted(ranked)]


def extract_video(path: Path, model: Path) -> tuple[np.ndarray, np.ndarray]:
    """Frames (T, 162) and their timestamps. The tracker starts from zero in every recording."""
    import cv2
    import mediapipe as mp

    cv2.setNumThreads(1)
    vision = mp.tasks.vision
    options = vision.HolisticLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(
            model_asset_path=str(model), delegate=mp.tasks.BaseOptions.Delegate.CPU
        ),
        running_mode=vision.RunningMode.VIDEO,
    )
    frames, times = [], []
    capture = cv2.VideoCapture(str(path))
    try:
        fps = capture.get(cv2.CAP_PROP_FPS)
        if not math.isfinite(fps) or fps <= 0:
            raise ValueError("Video has no valid frame rate.")
        next_ms = 0.0
        index = -1
        with vision.HolisticLandmarker.create_from_options(options) as tracker:
            while capture.grab():
                index += 1
                time_ms = index * 1000 / fps
                if time_ms + 1 < next_ms:
                    continue
                next_ms += 1000 / FPS
                ok, image = capture.retrieve()
                if not ok:
                    break
                scale = LONG_SIDE / max(image.shape[:2])
                if scale < 1:
                    image = cv2.resize(image, None, fx=scale, fy=scale, interpolation=cv2.INTER_AREA)
                rgb = cv2.cvtColor(image, cv2.COLOR_BGR2RGB)
                result = tracker.detect_for_video(
                    mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb), round(time_ms)
                )
                if len(result.pose_world_landmarks) < 23:
                    continue
                pose = convert_mediapipe_to_gltf(_points(result.pose_world_landmarks))
                if not np.linalg.norm(pose[11] - pose[12]) >= MIN_SHOULDER_SPAN_METERS:
                    continue
                hands = [
                    convert_mediapipe_to_gltf(_points(hand)) if len(hand) == 21 else None
                    for hand in (result.left_hand_world_landmarks, result.right_hand_world_landmarks)
                ]
                frame = normalize_anatomical_frame(pose, *hands)
                if np.isfinite(frame).all():
                    frames.append(frame)
                    times.append(time_ms)
    finally:
        capture.release()
    return np.asarray(frames, np.float32).reshape(-1, 162), np.asarray(times)


def process(member: str, archive: Path, model: Path, out: Path) -> str | None:
    target = out / output_name(member)
    if target.exists():
        return None
    try:
        with zipfile.ZipFile(archive) as source, tempfile.NamedTemporaryFile(suffix=Path(member).suffix) as video:
            video.write(source.read(member))
            video.flush()
            frames, times = extract_video(Path(video.name), model)
        partial_file = target.with_name(target.stem + ".part")
        with partial_file.open("wb") as stream:
            np.savez_compressed(stream, frames=frames, times=times, member=member)
        partial_file.rename(target)
        return None
    except (ValueError, zipfile.BadZipFile) as error:
        return f"{member}: {error}"


def pack(folder: Path, corpus: Path) -> None:
    frames, ends, sentences, signers, total, skipped = [], [], [], [], 0, 0
    for file in sorted(folder.glob("*.npz")):
        with np.load(file, allow_pickle=False) as data:
            member = str(data["member"])
            if len(data["frames"]) < 8:
                skipped += 1
                continue
            clip = resample_to_fps(data["frames"], data["times"])
        _, sentence, signer, _ = member.rsplit("/", 3)
        total += len(clip)
        frames.append(clip)
        ends.append(total)
        sentences.append(sentence_from_folder(sentence))
        signers.append(" ".join(signer.split()))
    np.savez_compressed(
        corpus, frames=np.concatenate(frames), ends=np.array(ends),
        sentences=np.array(sentences), signers=np.array(signers),
    )
    print(f"{len(ends)} recordings, {total} frames, {skipped} without usable tracking")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", nargs="+", type=Path)
    parser.add_argument("--pack", action="store_true")
    parser.add_argument("--workers", type=int, default=4)
    args = parser.parse_args()
    if args.pack:
        pack(*args.paths)
        return
    archive, model, out = args.paths
    out.mkdir(parents=True, exist_ok=True)
    with zipfile.ZipFile(archive) as source:
        members = by_repetition([n for n in source.namelist() if n.lower().endswith((".mp4", ".mov"))])
    job = partial(process, archive=archive, model=model, out=out)
    with ProcessPoolExecutor(args.workers) as pool:
        for done, problem in enumerate(pool.map(job, members, chunksize=4), 1):
            if problem:
                print(problem, flush=True)
            if done % 200 == 0:
                print(f"{done}/{len(members)}", flush=True)


if __name__ == "__main__":
    main()
