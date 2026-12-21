"""Research benchmark for nine annotated grammatical facial cues in Libras.
Freitas, Barbosa & Peres (2014), UCI DOI 10.24432/C59S3R, CC BY 4.0.
Not emotion inference, audiovisual translation, or a production camera model.
No face images, landmarks or trained facial models are written by this script.
"""
import argparse
import json
from pathlib import Path

import numpy as np
from sklearn.ensemble import RandomForestClassifier
from sklearn.linear_model import LogisticRegression
from sklearn.metrics import balanced_accuracy_score, f1_score, recall_score
from sklearn.pipeline import make_pipeline
from sklearn.preprocessing import StandardScaler

CUES = ("affirmative", "conditional", "doubt_question", "emphasis", "negative",
        "relative", "topics", "wh_question", "yn_question")
REGIONS = (slice(0, 8), slice(8, 16), slice(16, 26), slice(26, 36),
           slice(36, 48), slice(48, 68))


def extract_geometry(points):
    """Relative 2D features. Kinect z measurements are in different units.
    Remove position, scale and in-plane roll. Retain roll and its changes
    separately as observed movement, not as an identity feature.
    """
    if points.shape[1:] != (100, 2) or not np.isfinite(points).all():
        raise ValueError("expected finite T x 100 x 2 Kinect pixel coordinates")
    center = (points[:, 87] + points[:, 88]) / 2
    axis = points[:, 88] - points[:, 87]
    scale = np.linalg.norm(axis, axis=1)
    if (scale < 1e-6).any():
        raise ValueError("degenerate iris distances")
    unit = axis / scale[:, None]
    orthogonal = np.column_stack((-unit[:, 1], unit[:, 0]))
    relative = (points - center[:, None, :]) / scale[:, None, None]
    x = np.einsum("tni,ti->tn", relative, unit)
    y = np.einsum("tni,ti->tn", relative, orthogonal)
    canonical = np.stack((x, y), axis=-1)
    rows = []
    for region in REGIONS:
        block = canonical[:, region, :]
        widths = np.ptp(block, axis=1)
        mean = block.mean(axis=1)
        rows.extend((widths[:, 0], widths[:, 1], mean[:, 0], mean[:, 1],
                     widths[:, 1] / np.maximum(widths[:, 0], 1e-6)))
    # include nonmanual head motion, not inferred psychological states
    rows.extend((unit[:, 0], unit[:, 1], canonical[:, 89, 0], canonical[:, 89, 1]))
    rows.extend((canonical[:, 16:26, 1].mean(1) - canonical[:, :8, 1].mean(1),
                 canonical[:, 26:36, 1].mean(1) - canonical[:, 8:16, 1].mean(1)))
    return np.column_stack(rows).astype(np.float32)


def temporal(features, window=5):
    # Causal history resets at each source video. Never mix across signers.
    prefix = np.cumsum(np.vstack((np.zeros((1, features.shape[1]), dtype=features.dtype), features)), axis=0)
    stops = np.arange(1, len(features) + 1)
    starts = np.maximum(0, stops - window)
    mean = (prefix[stops] - prefix[starts]) / (stops - starts)[:, None]
    delta = features - features[np.maximum(0, np.arange(len(features)) - window)]
    return np.concatenate((features, mean, delta), axis=1).astype(np.float32)


def read_recording(path, signer, cue):
    stem = f"{signer}_{cue}"
    target = path / f"{stem}_targets.txt"
    if signer == "a" and cue == "doubt_question":
        target = path / "a_doubts_question_targets.txt"
    data = np.loadtxt(path / f"{stem}_datapoints.txt", skiprows=1, dtype=np.float64)
    labels = np.loadtxt(target, dtype=np.int64)
    if data.shape != (len(labels), 301) or set(np.unique(labels)) != {0, 1}:
        raise ValueError(f"unexpected recording schema: {stem}")
    points = data[:, 1:].reshape(-1, 100, 3)[:, :, :2]
    features = extract_geometry(points)
    return features, labels


def scores(expected, proposed):
    return {"balanced_accuracy": float(balanced_accuracy_score(expected, proposed)),
            "positive_f1": float(f1_score(expected, proposed, zero_division=0)),
            "negative_false_positive_rate": float(1 - recall_score(expected, proposed, pos_label=0, zero_division=0)),
            "positive_recall": float(recall_score(expected, proposed, pos_label=1, zero_division=0)),
            "frames": len(expected), "positive_frames": int(expected.sum())}


def benchmark(root):
    records = {(signer, cue): read_recording(root, signer, cue)
               for signer in ("a", "b") for cue in CUES}
    results = []
    for cue in CUES:
        for train, test in (("a", "b"), ("b", "a")):
            x, y = records[train, cue]
            held, truth = records[test, cue]
            # Fixed hyperparameters; no held-out signer used for fitting or tuning.
            static = make_pipeline(StandardScaler(), LogisticRegression(class_weight="balanced", max_iter=2000, random_state=42))
            dynamic = RandomForestClassifier(n_estimators=120, max_depth=8,
                                             class_weight="balanced_subsample", random_state=42, n_jobs=1)
            static.fit(x, y)
            dynamic.fit(temporal(x), y)
            result = {"cue": cue, "train_signer": train, "test_signer": test,
                      "static": scores(truth, static.predict(held)),
                      "dynamic": scores(truth, dynamic.predict(temporal(held)))}
            results.append(result)
    summary = {}
    for mode in ("static", "dynamic"):
        summary[mode] = {metric: float(np.mean([r[mode][metric] for r in results]))
                         for metric in ("balanced_accuracy", "positive_f1", "negative_false_positive_rate", "positive_recall")}
    per_cue = {cue: {mode: float(np.mean([r[mode]["balanced_accuracy"] for r in results if r["cue"] == cue]))
                     for mode in ("static", "dynamic")} for cue in CUES}
    return {"dataset": "10.24432/C59S3R", "license": "CC BY 4.0", "recordings": len(records),
            "frames": sum(len(y) for _, y in records.values()), "signers": 2,
            "folds": results, "summary": summary, "per_cue_balanced_accuracy": per_cue,
            "production_ready": False,
            "limitations": "Two signers; controlled Kinect recordings, binary within cue, not MediaPipe or continuous translation."}


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--data", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    args = parser.parse_args()
    result = benchmark(args.data)
    args.out.parent.mkdir(parents=True, exist_ok=True)
    args.out.write_text(json.dumps(result, indent=2))
    print(json.dumps({k: v for k, v in result.items() if k != "folds"}, indent=2))
