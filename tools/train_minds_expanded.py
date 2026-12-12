"""Train local MINDS research candidates, never using the production label order."""
from __future__ import annotations

import argparse
import json
import time
from concurrent.futures import ProcessPoolExecutor
from functools import partial
from pathlib import Path

import pandas as pd
import torch

from dataset_miner import _mine_video_clip, assemble_video_dataset, save_parquet
from minds_added_signs import ADDED_CONCEPTS, COHORTS, EXPANSION_CONCEPTS
from minds_repeat_dataset import SIGNERS, read_features, write_features
from minds_rgb_subset import MVP_OVERLAP
from train_export_onnx import train_and_export

VOCABULARY = tuple(MVP_OVERLAP.values()) + tuple(ADDED_CONCEPTS.values())
VOCABULARIES = {"12": VOCABULARY, "16": VOCABULARY + tuple(EXPANSION_CONCEPTS.values())}
EXPECTED_COUNTS = {
    "12": {"train": 154, "val": 24, "test": 36},
    "16": {"train": 182, "val": 32, "test": 48},
}



def data_for_training(
    base: Path, new_rows: list[dict], vocabulary: tuple[str, ...] = VOCABULARY
) -> pd.DataFrame:
    indices = {concept: idx for idx, concept in enumerate(vocabulary)}
    source = pd.read_parquet(base)
    original = source[~source["is_augmented"]].copy()
    original["class_index"] = original["concept_id"].map(indices)
    if original["class_index"].isna().any():
        raise ValueError("An original recording uses a label outside this experiment.")
    combined = pd.concat([original, pd.DataFrame(new_rows)], ignore_index=True)
    combined["class_index"] = combined["class_index"].astype(int)
    if combined["sample_id"].duplicated().any():
        raise ValueError("A recording ID is duplicated.")
    return assemble_video_dataset(combined, 6, 42, SIGNERS[7:9], SIGNERS[9:])


def run(base: Path, output: Path, wait: int = 2400, cohort: str = "12") -> dict:
    vocabulary = VOCABULARIES[cohort]
    indices = {concept: idx for idx, concept in enumerate(vocabulary)}
    if not base.is_file():
        raise FileNotFoundError("The frozen base parquet is required for this expansion.")
    output.mkdir(parents=True, exist_ok=True)
    store = output / "original-landmarks"
    store.mkdir(exist_ok=True)
    keys = [(signer, concept, "01") for signer in SIGNERS for concept in COHORTS[cohort].values()]
    deadline = time.monotonic() + wait
    clip_root = output / "clips"
    parse = partial(_mine_video_clip, language="LIBRAS",
                    model_path=Path("frontend/public/assets/mediapipe/holistic_landmarker.task"),
                    concept_indices=indices)
    jobs = {}
    pending = set(keys)
    for key in keys:
        try:
            read_features(store / ("_".join(key) + ".json"), key)
            pending.remove(key)
        except (OSError, TypeError, ValueError):
            pass
    with ProcessPoolExecutor(max_workers=2) as pool:
        last = -1
        while pending or jobs:
            if pending and time.monotonic() >= deadline:
                raise TimeoutError(f"Missing {len(pending)} recordings from the predeclared cohort.")
            for key in sorted(pending):
                if len(jobs) >= 2:
                    break
                signer, concept, number = key
                path = clip_root / signer / concept / (number + ".mp4")
                if path.is_file():
                    jobs[pool.submit(parse, (0, path))] = key
                    pending.remove(key)
            for future, key in list(jobs.items()):
                if not future.done():
                    continue
                del jobs[future]
                row = future.result()
                if row is None:
                    raise ValueError(f"Could not extract usable hands/pose: {key}")
                row["sample_id"] = "_".join(key)
                write_features(store / (row["sample_id"] + ".json"), row)
            count = len(keys) - len(pending) - len(jobs)
            if count != last:
                print(f"Additional signs: {count}/{len(keys)} validated", flush=True)
                last = count
            if pending or jobs:
                time.sleep(3)
    rows = [read_features(store / ("_".join(key) + ".json"), key) for key in keys]
    dataset = data_for_training(base, rows, vocabulary)
    expected = EXPECTED_COUNTS[cohort]
    if dataset[~dataset["is_augmented"]].groupby("split").size().to_dict() != expected:
        raise ValueError("Unexpected signer or dataset counts; will not train from incomplete splits.")
    stem = f"expanded-{cohort}"
    parquet = output / f"{stem}.parquet"
    save_parquet(dataset, parquet)
    torch.set_num_threads(2)
    return train_and_export(
        parquet, output / f"{stem}.onnx", output / f"{stem}.labels.json",
        output / f"{stem}.metrics.json", epochs=32, batch_size=32,
        architecture="temporal-conv", dataset_source=f"minds-kinect-expanded{cohort}",
        train_occlusion=True, train_pose_rejection=cohort == "16",
        experimental_vocabulary=vocabulary,
    )


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--wait", type=int, default=2400)
    parser.add_argument("--cohort", choices=VOCABULARIES, default="12")
    args = parser.parse_args()
    metrics = run(args.base, args.output, args.wait, args.cohort)
    print(json.dumps({key: metrics[key] for key in ("testRows", "testAccuracyUnseenSigners", "perClassMetrics")}, indent=2))
