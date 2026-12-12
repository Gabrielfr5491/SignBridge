"""Replay reserved Libras clips through the landmark extractor after camera-like changes."""
from __future__ import annotations

import argparse
import json
from concurrent.futures import ProcessPoolExecutor
from pathlib import Path

import cv2
import numpy as np
import pandas as pd

from dataset_miner import _mine_video_clip
from evaluate_minds_candidates import candidate
from evaluate_repeat_confidence import summarize
from minds_repeat_dataset import SIGNERS, read_features
from train_export_onnx import _extract_split_tensors
from train_minds_focus import INDEX, TARGETS, assignment

CONDITIONS = ("low_resolution", "low_resolution_dim", "side_cropped")


def transform_frame(frame: np.ndarray, condition: str) -> np.ndarray:
    if condition not in CONDITIONS:
        raise ValueError(f"Unknown camera condition: {condition}")
    if condition == "side_cropped":
        width = frame.shape[1]
        frame = frame[:, int(width * 0.22):int(width * 0.96)]
    height, width = frame.shape[:2]
    longest = 640 if condition == "side_cropped" else 360
    scale = min(1.0, longest / max(height, width))
    size = tuple(max(2, 2 * round(value * scale / 2)) for value in (width, height))
    frame = cv2.resize(frame, size, interpolation=cv2.INTER_AREA)
    if condition == "low_resolution_dim":
        frame = (frame.astype(np.float32) * 0.50).astype(np.uint8)
    return frame


def convert_clip(source: Path, output: Path, condition: str) -> None:
    cv2.setNumThreads(1)
    output.parent.mkdir(parents=True, exist_ok=True)
    staging = output.with_suffix(".partial.mp4")
    capture = cv2.VideoCapture(str(source))
    writer = None
    try:
        fps = capture.get(cv2.CAP_PROP_FPS)
        first_ok, frame = capture.read()
        if not first_ok or not np.isfinite(fps) or fps <= 0:
            raise ValueError(f"No frames or invalid FPS in {source.name}.")
        frame = transform_frame(frame, condition)
        height, width = frame.shape[:2]
        writer = cv2.VideoWriter(str(staging), cv2.VideoWriter_fourcc(*"mp4v"), fps, (width, height))
        if not writer.isOpened():
            raise RuntimeError("Could not open the local RGB video encoder.")
        writer.write(frame)
        while True:
            ok, frame = capture.read()
            if not ok:
                break
            writer.write(transform_frame(frame, condition))
    finally:
        if writer is not None:
            writer.release()
        capture.release()
    staging.replace(output)


def process(focus: Path, output: Path, key: tuple[str, str, str], condition: str) -> dict | None:
    person, label, number = key
    if condition == "original":
        return read_features(focus / "original-landmarks" / ("_".join(key) + ".json"), key)
    target = output / "clips" / condition / person / label / (number + ".mp4")
    if not target.is_file():
        convert_clip(focus / "clips" / person / label / (number + ".mp4"), target, condition)
    return _mine_video_clip((0, target), language="LIBRAS", concept_indices=INDEX,
                            model_path=Path("frontend/public/assets/mediapipe/holistic_landmarker.task"))


def cohort_report(rows: list[dict | None], sessions: dict) -> dict:
    available = [row for row in rows if row is not None]
    result = {"clips": len(rows), "tracking_failed": len(rows) - len(available), "models": {}}
    if available:
        windows, labels = _extract_split_tensors(pd.DataFrame(available))
        for name, model in sessions.items():
            logits = model.run(["logits"], {"landmarks": windows})[0]
            result["models"][name] = summarize(logits, labels)
    return result


def run(root: Path, output: Path) -> dict:
    focus = root / "minds-kinect-expand16-focus"
    keys = [
        (SIGNERS[signer - 1], label, f"{assignment(signer, gloss):02d}")
        for signer in (10, 11, 12) for gloss, label in TARGETS.items()
    ]
    for person, label, number in keys:
        if not (focus / "clips" / person / label / (number + ".mp4")).is_file():
            raise FileNotFoundError(f"Missing reserved clip: {person}/{label}/{number}")
    with ProcessPoolExecutor(max_workers=2) as pool:
        work = {
            condition: [pool.submit(process, focus, output, key, condition) for key in keys]
            for condition in ("original", *CONDITIONS)
        }
        rows = {}
        for condition, pending in work.items():
            rows[condition] = [task.result() for task in pending]
            print(f"Landmarks complete: {condition}", flush=True)
    sessions = {
        "base16": candidate(root / "minds-kinect-expand16"),
        "ritmo16": candidate(root / "minds-kinect-expand16-tempo"),
        "combinado16": candidate(root / "minds-kinect-expand16-focus-tempo"),
    }
    return {
        "people": 3,
        "signs": list(TARGETS.values()),
        "scope": "Six reserved clips from the same three people, not live webcam or new people.",
        "conditions": {condition: cohort_report(table, sessions) for condition, table in rows.items()},
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--root", type=Path, default=Path("tools/data/experiments"))
    parser.add_argument("--output", type=Path, required=True)
    args = parser.parse_args()
    args.output.mkdir(parents=True, exist_ok=True)
    report = run(args.root, args.output)
    (args.output / "metrics.json").write_text(json.dumps(report, indent=2) + "\n")
