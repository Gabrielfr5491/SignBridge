"""Train with new recordings of CINCO and FILHO and audit fresh held-out clips."""
from __future__ import annotations

import argparse
import json
import urllib.request
from concurrent.futures import ProcessPoolExecutor, ThreadPoolExecutor
from pathlib import Path

import numpy as np
import onnxruntime as ort
import pandas as pd
import torch

from dataset_miner import _mine_video_clip, save_parquet
from evaluate_repeat_confidence import summarize
from minds_repeat_dataset import SIGNERS, read_features, write_features
from minds_rgb_subset import RECORD, download_signer
from train_export_onnx import _extract_split_tensors, train_and_export
from train_minds_expanded import VOCABULARIES, data_for_training

TARGETS = {"cinco": "NUM_FIVE", "filho": "NOUN_SON"}
VOCABULARY = VOCABULARIES["16"]
INDEX = {name: idx for idx, name in enumerate(VOCABULARY)}


def assignment(signer: int, gloss: str) -> int | None:
    if 1 <= signer <= 7:
        return {"cinco": 3, "filho": 2}[gloss]
    if 10 <= signer <= 12:
        return {"cinco": 4, "filho": 3}[gloss]
    return None


def fetch(files: dict, output: Path, signer: int) -> None:
    for gloss, label in TARGETS.items():
        recording = assignment(signer, gloss)
        if recording is not None:
            download_signer(signer, files=files, output=output, per_concept=1,
                            concepts={gloss: label}, repetitions=(recording,))


def extract(output: Path, signer: int, gloss: str) -> dict:
    label = TARGETS[gloss]
    recording = assignment(signer, gloss)
    person = SIGNERS[signer - 1]
    number = f"{recording:02d}"
    key = (person, label, number)
    cache = output / "original-landmarks" / ("_".join(key) + ".json")
    if cache.is_file():
        return read_features(cache, key)
    path = output / "clips" / person / label / (number + ".mp4")
    row = _mine_video_clip((0, path), language="LIBRAS", concept_indices=INDEX,
                           model_path=Path("frontend/public/assets/mediapipe/holistic_landmarker.task"))
    if row is None:
        raise ValueError(f"No usable landmarks for {path.name} of {person}/{label}")
    row["sample_id"] = "_".join(key)
    write_features(cache, row)
    return read_features(cache, key)


def audit(candidate: Path, baseline: Path, rows: list[dict]) -> dict:
    x, y = _extract_split_tensors(pd.DataFrame(rows))
    options = ort.SessionOptions()
    options.intra_op_num_threads = options.inter_op_num_threads = 1
    result = {"clips": len(rows), "signers": len({r["signer_id"] for r in rows}), "models": {}}
    for name, path in (("base", baseline), ("more_real", candidate)):
        session = ort.InferenceSession(str(path), sess_options=options, providers=["CPUExecutionProvider"])
        logits = session.run(["logits"], {"landmarks": x})[0]
        predicted = logits.argmax(axis=1)
        result["models"][name] = {
            **summarize(logits, y),
            "correctBySign": {
                label: int(np.sum((y == INDEX[label]) & (predicted == y))) for label in TARGETS.values()
            },
        }
    return result


def run(base: Path, output: Path) -> None:
    (output / "original-landmarks").mkdir(parents=True, exist_ok=True)
    frozen = base / "expanded-16.parquet"
    baseline = base / "expanded-16.onnx"
    if not frozen.is_file() or not baseline.is_file():
        raise FileNotFoundError("The fixed 16-sign baseline is required.")
    with urllib.request.urlopen(RECORD, timeout=30) as response:
        metadata = json.load(response)
    if metadata["metadata"].get("license", {}).get("id") != "cc-by-4.0":
        raise ValueError("MINDS-Libras license no longer matches.")
    files = {item["key"]: item for item in metadata["files"]}
    signers = (10, 11, 12, 1, 2, 3, 4, 5, 6, 7)
    with ThreadPoolExecutor(max_workers=4) as pool:
        list(pool.map(lambda signer: fetch(files, output / "clips", signer), signers))
    with ProcessPoolExecutor(max_workers=2) as pool:
        rows = [job.result() for job in (
            [pool.submit(extract, output, signer, gloss) for signer in signers for gloss in TARGETS]
        )]
    held_out = [row for row in rows if row["signer_id"] in SIGNERS[9:]]
    additional = [row for row in rows if row["signer_id"] in SIGNERS[:7]]
    if (len(additional), len(held_out)) != (14, 6):
        raise ValueError("Expected 14 training clips and six reserved audit clips.")
    dataset = data_for_training(frozen, additional, VOCABULARY)
    existing = pd.read_parquet(frozen)
    for split in ("val", "test"):
        pd.testing.assert_frame_equal(
            existing[existing.split == split].reset_index(drop=True),
            dataset[dataset.split == split].reset_index(drop=True),
        )
    if set(dataset["sample_id"]) & {row["sample_id"] for row in held_out}:
        raise ValueError("Fresh audit recordings overlap the training dataset.")
    parquet = output / "expanded-16.parquet"
    save_parquet(dataset, parquet)
    torch.set_num_threads(2)
    candidate = output / "expanded-16.onnx"
    train_and_export(parquet, candidate, output / "expanded-16.labels.json",
                     output / "expanded-16.metrics.json", epochs=32, batch_size=32,
                     architecture="temporal-conv", dataset_source="minds-kinect-expanded16-focus",
                     train_occlusion=True, train_pose_rejection=True, experimental_vocabulary=VOCABULARY)
    result = audit(candidate, baseline, held_out)
    (output / "fresh-audit.json").write_text(json.dumps(result, indent=2) + "\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--base", required=True, type=Path)
    parser.add_argument("--output", required=True, type=Path)
    args = parser.parse_args()
    run(args.base, args.output)
