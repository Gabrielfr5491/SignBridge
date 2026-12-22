"""Turn the MINDS-Libras videos into a corpus for train_libras_sequence.py --extra.

    python extract_minds_landmarks.py videos_folder holistic_landmarker.task out_dir
    python extract_minds_landmarks.py --pack out_dir minds.npz

Unzip the archives of https://zenodo.org/records/2667329 (Rezende et al., CC BY 4.0) into videos_folder.
Every recording is one of 20 isolated signs, so its word is the whole sentence. Only coordinates are
kept, and they stay out of Git (tools/data/ is ignored).
"""

from __future__ import annotations

import argparse
import re
from concurrent.futures import ProcessPoolExecutor
from functools import partial
from pathlib import Path

import numpy as np

from extract_uece_landmarks import extract_video
from libras_sequence import resample_to_fps

NAME = re.compile(r"^\d\d(?P<sign>\D+)Sinalizador(?P<signer>\d\d)-(?P<take>\d+)$")
ACCENTED = {"america": "América", "maca": "Maçã"}


def label(name: str) -> tuple[str, str]:
    """``15MacaSinalizador03-2`` -> ("Maçã", "MINDS 03")."""
    match = NAME.match(name)
    if not match:
        raise ValueError(f"Not a MINDS-Libras recording: {name}")
    sign = match["sign"]
    return ACCENTED.get(sign.casefold(), sign), f"MINDS {match['signer']}"


def process(video: Path, model: Path, out: Path) -> str | None:
    target = out / f"{video.stem}.npz"
    if target.exists():
        return None
    try:
        frames, times = extract_video(video, model)
    except ValueError as error:
        return f"{video.name}: {error}"
    partial_file = target.with_suffix(".part")
    with partial_file.open("wb") as stream:
        np.savez_compressed(stream, frames=frames, times=times)
    partial_file.rename(target)
    return None


def pack(folder: Path, corpus: Path) -> None:
    clips, sentences, signers = [], [], []
    for file in sorted(folder.glob("*.npz")):
        with np.load(file, allow_pickle=False) as data:
            if len(data["frames"]) < 8:
                continue
            clips.append(resample_to_fps(data["frames"], data["times"]))
        sign, signer = label(file.stem)
        sentences.append(sign)
        signers.append(signer)
    np.savez_compressed(
        corpus, frames=np.concatenate(clips), ends=np.cumsum([len(c) for c in clips]),
        sentences=np.array(sentences), signers=np.array(signers),
    )
    print(f"{len(clips)} recordings, {len(set(sentences))} signs, {len(set(signers))} people")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("paths", nargs="+", type=Path)
    parser.add_argument("--pack", action="store_true")
    parser.add_argument("--workers", type=int, default=4)
    args = parser.parse_args()
    if args.pack:
        pack(*args.paths)
        return
    videos, model, out = args.paths
    out.mkdir(parents=True, exist_ok=True)
    files = sorted(f for f in videos.rglob("*.mp4") if NAME.match(f.stem))
    with ProcessPoolExecutor(args.workers) as pool:
        for problem in pool.map(partial(process, model=model, out=out), files):
            if problem:
                print(problem, flush=True)


if __name__ == "__main__":
    main()
