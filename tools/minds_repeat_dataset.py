"""Build the fixed MINDS-Libras repeat benchmark, with resumable local extraction."""
from __future__ import annotations

import argparse
import json
import time
from concurrent.futures import ProcessPoolExecutor
from functools import partial
from pathlib import Path

import pandas as pd

from dataset_miner import _mine_video_clip, assemble_video_dataset, save_parquet
from minds_rgb_subset import MVP_OVERLAP

SIGNERS = tuple(f"minds-{n:02d}" for n in range(1, 13))
CONCEPTS = tuple(MVP_OVERLAP.values())


def assignment() -> tuple[list[tuple[str, str, str]], list[tuple[str, str, str]]]:
    """Previous recordings are reused only for train/validation, never fresh evaluation."""
    cached = [(person, concept, "01") for person in SIGNERS[:9] for concept in CONCEPTS]
    repeat = [
        (person, concept, "02")
        for person in (*SIGNERS[:7], *SIGNERS[9:])
        for concept in CONCEPTS
    ]
    return cached, repeat


def read_features(path: Path, expected: tuple[str, str, str]) -> dict:
    row = json.loads(path.read_text())
    person, concept, number = expected
    if (
        not isinstance(row, dict)
        or row.get("signer_id") != person
        or row.get("concept_id") != concept
        or row.get("sample_id") != f"{person}_{concept}_{number}"
        or len(row.get("features", [])) != 4860
        or row.get("is_augmented") is not False
    ):
        raise ValueError(f"Invalid original landmarks for {path.name}")
    return row


def row_path(folder: Path, key: tuple[str, str, str]) -> Path:
    return folder / ("_".join(key) + ".json")


def write_features(path: Path, row: dict) -> None:
    staging = path.with_suffix(".partial")
    staging.write_text(json.dumps(row))
    staging.replace(path)


def run(base: Path, clips: Path, output: Path, model: Path, workers: int, wait: int) -> None:
    old_keys, new_keys = assignment()
    # Fail fast if the previous cache doesn't exactly match the frozen experiment.
    fixed = [read_features(row_path(base, key), key) for key in old_keys]
    output.mkdir(parents=True, exist_ok=True)
    cache = output / "original-landmarks"
    cache.mkdir(exist_ok=True)
    finish_by = time.monotonic() + wait
    parse = partial(_mine_video_clip, language="LIBRAS", model_path=model)
    pending = set(new_keys)
    for key in new_keys:
        try:
            read_features(row_path(cache, key), key)
            pending.remove(key)
        except (OSError, ValueError, TypeError):
            pass

    with ProcessPoolExecutor(max_workers=workers) as pool:
        jobs = {}
        last_count = None
        while pending or jobs:
            if time.monotonic() > finish_by:
                if pending:
                    raise TimeoutError(f"{len(pending)} expected repeat recordings are still missing")
                # Already queued media may finish past the download deadline.
            for key in sorted(pending):
                if len(jobs) >= workers:
                    break
                person, concept, number = key
                clip = clips / person / concept / (number + ".mp4")
                if clip.is_file():
                    jobs[pool.submit(parse, (0, clip))] = key
                    pending.remove(key)
            for future in list(jobs):
                if not future.done():
                    continue
                key = jobs.pop(future)
                row = future.result()
                if row is None:
                    raise ValueError(f"Tracker returned no usable signal for {_name(key)}")
                row["sample_id"] = "_".join(key)
                path = row_path(cache, key)
                write_features(path, row)
                read_features(path, key)
            count = len(new_keys) - len(pending) - len(jobs)
            if count != last_count:
                print(f"New repeats validated: {count}/{len(new_keys)}", flush=True)
                last_count = count
            if pending or jobs:
                time.sleep(2)

    rows = fixed + [read_features(row_path(cache, key), key) for key in new_keys]
    df = assemble_video_dataset(pd.DataFrame(rows), 6, 42, SIGNERS[7:9], SIGNERS[9:])
    expected = {"train": 140, "val": 20, "test": 30}
    actual = df[~df["is_augmented"]].groupby("split").size().to_dict()
    if actual != expected:
        raise ValueError(f"Unexpected original split sizes: {actual}")
    save_parquet(df, output / "libras.parquet")
    print(df.groupby(["split", "is_augmented"]).size().to_string())


def _name(key: tuple[str, str, str]) -> str:
    return "/".join(key)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, type=Path, help="Original landmark cache from v2")
    parser.add_argument("--clips", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--model", type=Path, default=Path("frontend/public/assets/mediapipe/holistic_landmarker.task"))
    parser.add_argument("--workers", type=int, choices=range(1, 4), default=2)
    parser.add_argument("--wait", type=int, default=2400, help="Seconds to wait for the remaining files")
    args = parser.parse_args()
    run(args.base, args.clips, args.output, args.model, args.workers, args.wait)
