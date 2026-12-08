"""Compare two SignBridge ONNX candidates on the same held-out windows, without promoting either."""
import argparse
import json
from pathlib import Path
from time import perf_counter_ns

import numpy as np
import onnxruntime as ort
import pandas as pd
from sklearn.metrics import f1_score

from mvp_catalog import MVP_CONCEPT_IDS
from landmark_occlusion import SCENARIOS, mask_hands
from train_export_onnx import _extract_split_tensors, validate_no_person_leakage


def evaluate_models(baseline: Path, candidate: Path, dataset: Path, rounds: int, occlusion_seed: int | None = None) -> dict:
    df = pd.read_parquet(dataset)
    train, val, test = (df[df["split"] == split] for split in ("train", "val", "test"))
    if any(part.empty for part in (train, val, test)):
        raise ValueError("All three signer splits must have samples.")
    validate_no_person_leakage(train, val, test)
    x, y = _extract_split_tensors(test)
    rng = np.random.default_rng(occlusion_seed) if occlusion_seed is not None else None
    masked = {name: mask_hands(x, rng, name) for name in SCENARIOS} if rng is not None else {}
    paths = {"baseline": baseline, "candidate": candidate}
    options = ort.SessionOptions()
    options.intra_op_num_threads = 1
    options.inter_op_num_threads = 1
    sessions = {
        name: ort.InferenceSession(str(path), sess_options=options, providers=["CPUExecutionProvider"])
        for name, path in paths.items()
    }
    windows = [window[None, ...] for window in x]
    latencies: dict[str, list[float]] = {name: [] for name in paths}
    metrics: dict[str, dict] = {}
    for name, session in sessions.items():
        for window in windows[:30]:
            session.run(["logits"], {"landmarks": window})
        prediction = session.run(["logits"], {"landmarks": x})[0].argmax(axis=1)
        metrics[name] = {
            "bytes": paths[name].stat().st_size,
            "accuracy": float(np.mean(prediction == y)),
            "macro_f1_supported": float(f1_score(y, prediction, labels=np.unique(y), average="macro", zero_division=0)),
            "per_class": {
                MVP_CONCEPT_IDS[int(label)]: {
                    "correct": int(((prediction == label) & (y == label)).sum()),
                    "support": int((y == label).sum()),
                }
                for label in np.unique(y)
            },
        }
        if masked:
            metrics[name]["occlusion"] = {}
            for scenario, features in masked.items():
                prediction = session.run(["logits"], {"landmarks": features})[0].argmax(axis=1)
                metrics[name]["occlusion"][scenario] = {
                    "accuracy": float(np.mean(prediction == y)),
                    "macro_f1_supported": float(f1_score(y, prediction, labels=np.unique(y), average="macro", zero_division=0)),
                }
    for round_index in range(rounds):
        order = list(sessions) if round_index % 2 == 0 else list(reversed(sessions))
        for name in order:
            run = sessions[name].run
            for window in windows:
                start = perf_counter_ns()
                run(["logits"], {"landmarks": window})
                latencies[name].append((perf_counter_ns() - start) / 1_000_000)
    for name, timings in latencies.items():
        metrics[name].update(p50_ms=float(np.percentile(timings, 50)), p95_ms=float(np.percentile(timings, 95)))
    return {
        "test_windows": len(windows),
        "held_out_signers": int(test["signer_id"].nunique()),
        "labels_present_in_test": int(test["class_index"].nunique()),
        "rounds": rounds,
        "runtime": f"ONNX Runtime {ort.__version__}, CPU, 1 thread",
        "scope": "inference only; excludes capture, segmentation and network",
        **metrics,
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--baseline", type=Path, required=True)
    parser.add_argument("--candidate", type=Path, required=True)
    parser.add_argument("--dataset", type=Path, required=True)
    parser.add_argument("--occlusion-seed", type=int, default=None)
    parser.add_argument("--rounds", type=int, default=4)
    args = parser.parse_args()
    if args.rounds < 1:
        parser.error("--rounds must be at least 1")
    print(json.dumps(evaluate_models(args.baseline, args.candidate, args.dataset, args.rounds, args.occlusion_seed), indent=2))


if __name__ == "__main__":
    main()
