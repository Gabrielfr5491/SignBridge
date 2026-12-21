"""Fit the four-sign MINDS decoder using training signers and explicit controls."""

import argparse
import json
import random
from pathlib import Path

import numpy as np
import torch
from sklearn.ensemble import ExtraTreesClassifier

from minds_temporal import motion_features, probabilities, temporal_decode
from train_continuous_libras import edit_distance
from train_minds_sequences import SIGNERS, VOCAB, examples, load_clips

CONTROLS = ("02Aluno", "15Maca")
NOVEL = ("09Barulho", "17Ruim")


def controls(folder, people, novel=False):
    classes = NOVEL if novel else CONTROLS
    takes = (1, 2) if novel else (1,)
    return [
        np.load(folder / f"{name}Sinalizador{person}-{take}.npy", allow_pickle=False)
        for person in people
        for name in classes
        for take in takes
    ]


def fit(people, negatives):
    features, targets = [], []
    for person in people:
        for label, clips in person.items():
            for clip in clips:
                x = motion_features(clip.numpy())
                # Use central frames for the sign and outer frames for rest.
                # Omit the uncertain intervals between these two regions.
                t = (np.arange(len(x)) + 0.5) / len(x)
                active = np.abs(t - 0.5) <= 0.22
                keep = active | (np.abs(t - 0.5) >= 0.39)
                features.append(x[keep])
                targets.extend(np.where(active[keep], label, 0))
    for negative in negatives:
        features.append(motion_features(negative))
        targets.extend([0] * len(negative))
    clf = ExtraTreesClassifier(
        n_estimators=160,
        max_depth=14,
        min_samples_leaf=2,
        class_weight="balanced",
        random_state=42,
        n_jobs=1,
    )
    return clf.fit(np.concatenate(features), targets)


def export_trees(clf):
    trees = [est.tree_ for est in clf.estimators_]
    offsets = np.cumsum([0] + [t.node_count for t in trees[:-1]])
    arrays = [np.array(offsets, dtype=np.int32)]
    for field in ("children_left", "children_right"):
        parts = []
        for tree, offset in zip(trees, offsets):
            child = getattr(tree, field)
            parts.append(np.where(child < 0, -1, child + offset))
        arrays.append(np.concatenate(parts).astype(np.int32))
    arrays.append(
        np.concatenate([t.feature.clip(min=0) for t in trees]).astype(np.int32)
    )
    arrays.append(np.concatenate([t.threshold for t in trees]))
    values = np.concatenate([t.value[:, 0, :] for t in trees])
    arrays.append(values / values.sum(axis=1, keepdims=True))
    return arrays


def sequence_data(people, seed):
    return [(x.numpy(), ids) for x, _, ids in examples(people, random.Random(seed), 48)]


def single_data(people):
    return [
        (x.numpy(), [label])
        for person in people
        for label, clips in person.items()
        for x in clips
    ]


def prepare(clf, data):
    features = [motion_features(x) for x, _ in data]
    probs = clf.predict_proba(np.concatenate(features))
    chunks = np.split(probs, np.cumsum(list(map(len, features)))[:-1])
    return [(chunk, ids) for chunk, (_, ids) in zip(chunks, data)]


def metrics(rows, switch, bias):
    exact = edits = total = empty = 0
    for probs, ids in rows:
        guess = temporal_decode(probs, switch, bias)
        exact += guess == ids
        edits += edit_distance(ids, guess)
        total += len(ids)
        empty += not guess
    return {
        "samples": len(rows),
        "exact": exact,
        "empty": empty,
        "edits": edits,
        "reference_signs": total,
        "gloss_error_rate": edits / total if total else None,
    }


def calibrate(calibration, control_calibration):
    candidates = []
    for switch in (1, 2, 3, 4, 6, 8):
        for bias in (-0.35, 0.0, 0.35, 0.7):
            m = metrics(calibration, switch, bias)
            n = metrics(control_calibration, switch, bias)
            loss = m["gloss_error_rate"] + (1 - n["empty"] / n["samples"])
            candidates.append((loss, -m["exact"], switch, bias, m, n))
    return min(candidates)


def train(folder, negatives, out):
    training = [load_clips(folder, p) for p in SIGNERS["train"]]
    validation = [load_clips(folder, p) for p in SIGNERS["validation"]]
    clf = fit(training, controls(negatives, SIGNERS["train"]))
    val = prepare(clf, sequence_data(validation, 73))
    rejects = prepare(
        clf, [(x, []) for x in controls(negatives, SIGNERS["validation"])]
    )
    # Tune on out-of-fold training predictions plus the validation signer.
    # The final forest still only uses the five training signers.
    calibration = val.copy()
    control_calibration = rejects.copy()
    for idx, signer in enumerate(SIGNERS["train"]):
        others = [p for p in SIGNERS["train"] if p != signer]
        fold = fit(training[:idx] + training[idx + 1 :], controls(negatives, others))
        calibration += prepare(fold, sequence_data([training[idx]], 73 + idx)[:18])
        control_calibration += prepare(
            fold, [(x, []) for x in controls(negatives, [signer])]
        )
    _, _, switch, bias, signed, negative = calibrate(calibration, control_calibration)
    tables = export_trees(clf)
    x = motion_features(training[0][1][0].numpy())
    np.testing.assert_allclose(probabilities(tables, x), clf.predict_proba(x))
    state = {
        "architecture": "temporal_forest_v1",
        "features": 186,
        "glosses": VOCAB,
        "research_only": True,
        "artificial_sequences": True,
        "switch": switch,
        "bias": bias,
        "tables": [torch.from_numpy(a) for a in tables],
    }
    out.mkdir(parents=True, exist_ok=True)
    torch.save(state, out / "temporal.pt")
    report = {
        "production_ready": False,
        "artificial_sequences": True,
        "switch": switch,
        "bias": bias,
        "calibration": signed,
        "calibration_negative": negative,
        "validation": metrics(val, switch, bias),
        "validation_negative": metrics(rejects, switch, bias),
    }
    (out / "validation.json").write_text(json.dumps(report, indent=2))
    print(report)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("folder", type=Path)
    p.add_argument("controls", type=Path)
    p.add_argument("--out", type=Path, required=True)
    args = p.parse_args()
    train(args.folder, args.controls, args.out)
