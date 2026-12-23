"""Signer-disjoint isolated MINDS-Libras benchmark from real MediaPipe trajectories.

This 2D/image-coordinate experiment is NOT compatible with SignBridge's
world-coordinate ONNX model without separate export, calibration and real-camera
evaluation. It does not perform continuous sentence translation.
"""
import argparse
import json
import re
from collections import defaultdict
from pathlib import Path

import numpy as np
import pyarrow.parquet as pq
import torch
from torch import nn
from torch.utils.data import DataLoader, TensorDataset

POSE = ("nose", "left_shoulder", "right_shoulder", "left_elbow", "right_elbow",
        "left_wrist", "right_wrist", "left_hip", "right_hip")
HAND = ("wrist", "thumb_cmc", "thumb_mcp", "thumb_ip", "thumb_tip",
        "index_finger_mcp", "index_finger_pip", "index_finger_dip", "index_finger_tip",
        "middle_finger_mcp", "middle_finger_pip", "middle_finger_dip", "middle_finger_tip",
        "ring_finger_mcp", "ring_finger_pip", "ring_finger_dip", "ring_finger_tip",
        "pinky_mcp", "pinky_pip", "pinky_dip", "pinky_tip")
POSE_SIZE = len(POSE) * 2
HAND_SIZE = 66
FEATURES = POSE_SIZE + 2 * HAND_SIZE
FRAMES = 48
ASPECT = 16 / 9  # original MINDS RGB source uses landscape 1920x1080


def frame_features(pose, hands):
    """Normalize global pose/wrist locations; retain local finger articulation.
    Match unordered tracked hands to pose wrists by image-space proximity.
    Masks distinguish missing observations from legitimate zero values.
    """
    pose = np.asarray(pose, dtype=np.float32).copy()
    hands = np.asarray(hands, dtype=np.float32).copy()
    pose[:, 0] *= ASPECT
    hands[:, :, 0] *= ASPECT
    hands[:, :, 2] *= ASPECT
    shoulder_width = np.linalg.norm(pose[1] - pose[2])
    if not np.isfinite(pose).all() or not np.isfinite(shoulder_width) or shoulder_width < 1e-5:
        return None
    center = (pose[1] + pose[2]) / 2
    body = (pose - center) / shoulder_width
    available = [i for i, hand in enumerate(hands)
                 if np.isfinite(hand).all() and np.linalg.norm(hand[9] - hand[0]) > 1e-5]
    assignment = {}
    if len(available) == 2:
        costs = [[np.linalg.norm(hands[h, 0, :2] - pose[w]) for w in (5, 6)] for h in available]
        if costs[0][0] + costs[1][1] <= costs[0][1] + costs[1][0]:
            assignment = {0: available[0], 1: available[1]}
        else:
            assignment = {1: available[0], 0: available[1]}
    elif available:
        h = available[0]
        side = int(np.argmin([np.linalg.norm(hands[h, 0, :2] - pose[w]) for w in (5, 6)]))
        assignment = {side: h}
    row = [*body.flatten()]
    for side in (0, 1):
        if side not in assignment:
            row.extend([0.] * HAND_SIZE)
            continue
        hand = hands[assignment[side]]
        pivot = hand[0]
        hand_scale = np.linalg.norm(hand[9] - pivot)
        local = (hand - pivot) / hand_scale
        wrist = (pivot[:2] - center) / shoulder_width
        row.extend([1., *wrist, *local.flatten()])
    return np.clip(np.asarray(row, dtype=np.float32), -10, 10)


def read_sequences(directory):
    cols = ["category", "person", "video_name", "frame"]
    names_pose = [f"pose_{n}_{axis}" for n in POSE for axis in "xy"]
    names_hand = [f"hand_{h}_{n}_{axis}" for h in (0, 1) for n in HAND for axis in "xyz"]
    clips = defaultdict(list)
    metadata = {}
    labels = {}
    for file in sorted(directory.glob("*.selected.parquet")):
        table = pq.read_table(file, columns=cols + names_pose + names_hand)
        pose = np.column_stack([table[n].to_numpy(zero_copy_only=False) for n in names_pose]).reshape(-1, len(POSE), 2)
        hands = np.column_stack([table[n].to_numpy(zero_copy_only=False) for n in names_hand]).reshape(-1, 2, len(HAND), 3)
        categories, persons, videos, frames = [table[n].to_pylist() for n in cols]
        for cat, person, video, time, p, h in zip(categories, persons, videos, frames, pose, hands):
            if cat is None or person is None or video is None or time is None:
                raise ValueError("missing source metadata")
            cat, person, time = int(cat), int(person), int(time)
            match = re.match(r"^(\d{2})(.+?)Sinalizador(\d+)-\d+\.mp4$", Path(video).name)
            if not match or int(match[1]) != cat or int(match[3]) != person:
                raise ValueError("filename/class/signer mismatch")
            if cat in labels and labels[cat] != match[2]:
                raise ValueError("inconsistent label")
            labels[cat] = match[2]
            if video in metadata and metadata[video] != (cat, person):
                raise ValueError("inconsistent video metadata")
            metadata[video] = (cat, person)
            feature = frame_features(p, h)
            if feature is not None:
                clips[video].append((time, feature))
    rows = []
    missing = 0
    for video, seq in clips.items():
        seq.sort(key=lambda x: x[0])
        if len({t for t, _ in seq}) != len(seq):
            raise ValueError("duplicated video/frame")
        x = np.stack([v for _, v in seq])
        visible = (x[:, POSE_SIZE] > 0) | (x[:, POSE_SIZE + HAND_SIZE] > 0)
        if len(x) < 8 or visible.sum() < 4:
            missing += 1
            continue
        first, last = np.flatnonzero(visible)[[0, -1]]
        x = x[max(0, first - 4):min(len(x), last + 5)]
        x = x[np.rint(np.linspace(0, len(x) - 1, FRAMES)).astype(int)]
        cat, person = metadata[video]
        rows.append((x, cat, person))
    return rows, labels, missing + (len(metadata) - len(clips))


class TemporalModel(nn.Module):
    def __init__(self, features, classes):
        super().__init__()
        self.encoder = nn.Sequential(
            nn.Conv1d(features, 64, 5, padding=2), nn.BatchNorm1d(64), nn.GELU(),
            nn.Conv1d(64, 96, 5, padding=2), nn.BatchNorm1d(96), nn.GELU(),
            nn.MaxPool1d(2),
            nn.Conv1d(96, 96, 3, padding=1), nn.BatchNorm1d(96), nn.GELU(),
            nn.AdaptiveAvgPool1d(4),
        )
        self.head = nn.Sequential(nn.Flatten(), nn.Dropout(.2), nn.Linear(384, classes))

    def forward(self, x):
        return self.head(self.encoder(x.transpose(1, 2)))


def score(model, data):
    model.eval()
    predictions, confidence, labels = [], [], []
    with torch.no_grad():
        for x, y in DataLoader(data, batch_size=64):
            conf, p = model(x).softmax(-1).max(-1)
            predictions.extend(p.tolist()); confidence.extend(conf.tolist()); labels.extend(y.tolist())
    p, y, c = np.array(predictions), np.array(labels), np.array(confidence)
    per_class = {str(int(i)): {"correct": int(((p == y) & (y == i)).sum()), "count": int((y == i).sum())}
                 for i in np.unique(y)}
    return {"correct": int((p == y).sum()), "count": len(y), "accuracy": float((p == y).mean()),
            "macro_accuracy": float(np.mean([v["correct"] / v["count"] for v in per_class.values()])),
            "per_class": per_class}, p, y, c


def train(data, classes, epochs, hand_only):
    torch.manual_seed(42)
    input_features = FEATURES - POSE_SIZE if hand_only else FEATURES
    model = TemporalModel(input_features, len(classes))
    opt = torch.optim.AdamW(model.parameters(), lr=0.002)
    best = None
    best_accuracy = -1
    for epoch in range(epochs):
        model.train()
        for x, y in DataLoader(data["train"], batch_size=32, shuffle=True):
            opt.zero_grad()
            loss = nn.functional.cross_entropy(model(x), y)
            loss.backward()
            nn.utils.clip_grad_norm_(model.parameters(), 1)
            opt.step()
        val, *_ = score(model, data["validation"])
        if val["macro_accuracy"] > best_accuracy:
            best_accuracy = val["macro_accuracy"]
            best = ({k: v.detach().clone() for k, v in model.state_dict().items()}, epoch + 1)
        if (epoch + 1) % 5 == 0:
            print("hands" if hand_only else "pose+hands", epoch + 1, val["accuracy"], flush=True)
    model.load_state_dict(best[0])
    validation, vp, vy, vc = score(model, data["validation"])
    # Determine a confidence threshold on validation only; require at least
    # 90% precision and 25% coverage or report that none qualified.
    threshold = None
    for q in (.5, .6, .7, .8, .9, .95):
        mask = vc >= q
        if mask.mean() >= .25 and (vp[mask] == vy[mask]).mean() >= .9:
            threshold = q
            break
    test, tp, ty, tc = score(model, data["test"])
    if threshold is not None:
        mask = tc >= threshold
        test["at_validation_threshold"] = {"threshold": threshold, "accepted": int(mask.sum()),
                                           "correct_accepted": int(((tp == ty) & mask).sum()),
                                           "coverage": float(mask.mean()),
                                           "accuracy_accepted": float((tp[mask] == ty[mask]).mean()) if mask.any() else None}
    else:
        test["at_validation_threshold"] = None
    return model, {"epoch": best[1], "validation": validation, "test": test}


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--data", required=True, type=Path)
    p.add_argument("--out", required=True, type=Path)
    p.add_argument("--epochs", type=int, default=25)
    a = p.parse_args()
    torch.set_num_threads(4); torch.set_num_interop_threads(1)
    rows, source_labels, skipped = read_sequences(a.data)
    people = sorted({person for _, _, person in rows})
    if len(people) < 8 or len(source_labels) != 20:
        raise ValueError("insufficient signer or class coverage for this benchmark")
    held = 3 if len(people) >= 10 else 2
    splits = {"train": people[:-(held + 2)], "validation": people[-(held + 2):-held], "test": people[-held:]}
    classes = sorted(source_labels)
    ids = {c: i for i, c in enumerate(classes)}
    a.out.mkdir(parents=True, exist_ok=True)
    results = {"source": "MINDS-Libras DOI 10.5281/zenodo.2667329",
               "derived_source": "danielelvs/minds_mediapipe", "license_source": "CC BY 4.0",
               "signers": len(people), "split_signer_ids": splits,
               "source_labels": {str(ids[c]): source_labels[c] for c in classes},
               "skipped_recordings": skipped, "counts": {}, "candidates": {}, "production_ready": False}
    for hand_only in (False, True):
        tensors = {}
        for split, signers in splits.items():
            subset = [(x, ids[cat]) for x, cat, person in rows if person in signers]
            if len({y for _, y in subset}) != len(classes):
                raise ValueError("missing labels in signer-disjoint partition")
            x = np.stack([z[0][:, POSE_SIZE:] if hand_only else z[0] for z in subset])
            y = torch.tensor([z[1] for z in subset], dtype=torch.long)
            tensors[split] = TensorDataset(torch.from_numpy(x), y)
            results["counts"][split] = len(y)
        print("split",results["counts"],flush=True)
        model, metrics = train(tensors, classes, a.epochs, hand_only)
        mode = "hands_only" if hand_only else "pose_hands"
        results["candidates"][mode] = metrics
        # Private checkpoints; no raw motion coordinates or identity model.
        torch.save({"state_dict": model.state_dict(), "classes": [source_labels[c] for c in classes],
                    "mode": mode, "research_only": True, "features": FEATURES - POSE_SIZE if hand_only else FEATURES,
                    "frames": FRAMES}, a.out / (mode + "-candidate.pt"))
    (a.out / "metrics.json").write_text(json.dumps(results, indent=2))
    print(json.dumps({k:v for k,v in results.items() if k!="candidates"}),flush=True)
    print(json.dumps({mode:{key: {k:v for k,v in m[key].items() if k!="per_class"} for key in ("validation","test")}
                      for mode,m in results["candidates"].items()}),flush=True)

if __name__=="__main__":main()
