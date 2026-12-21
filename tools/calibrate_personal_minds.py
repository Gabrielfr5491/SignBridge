"""Determine rejection rules on development signers. No template export."""

import argparse
import json
from pathlib import Path

import torch

from minds_temporal import Ensemble
from personal_minds import LABELS, PersonalModel
from train_minds_conv import BACKGROUND, UNSEEN, other_signs
from train_minds_sequences import SIGNERS, VOCAB, load_clips
from train_minds_temporal import controls


def person_data(folder, additional, person):
    reference = load_clips(folder, person, (1,))
    queries = load_clips(folder, person, (2, 3))
    more = load_clips(additional, person, (4, 5))
    examples = [x[0].numpy() for x in reference.values()]
    rows = [(x.numpy(), i - 1) for i in queries for x in queries[i] + more[i]]
    if len(rows) != 16:
        raise ValueError("Incomplete set of query clips")
    return PersonalModel(examples), rows


def tune(folder, extra, negatives, other):
    known, unknown = [], []
    for person in SIGNERS["train"] + SIGNERS["validation"]:
        model, rows = person_data(folder, extra, person)
        known.extend((model.rank(x), label) for x, label in rows)
        controls_x = controls(negatives, [person]) + other_signs(
            other, [person], BACKGROUND
        )
        unknown.extend(model.rank(x) for x in controls_x)
    options = []
    for radius in (0.45, 0.55, 0.65, 0.75, 0.85, 1.0, 1.2, 1.5):
        for ratio in (0.65, 0.75, 0.85, 0.9, 0.95):
            correct = sum(
                i == label and r <= radius and d <= ratio for (i, r, d), label in known
            )
            false = sum(r <= radius and d <= ratio for _, r, d in unknown)
            options.append(
                (1 - correct / len(known) + false / len(unknown), false, radius, ratio)
            )
    _, _, radius, ratio = min(options)
    return {"radius": radius, "ratio": ratio}


def evaluate(folder, extra, heldout, negatives, other, refit):
    thresholds = tune(folder, extra, negatives, other)
    baseline = Ensemble(torch.load(refit, map_location="cpu", weights_only=True))
    report = {
        "thresholds": thresholds,
        "production_ready": False,
        "isolated_signs_only": True,
        "examples_per_class": 1,
        "personalized_signers": 2,
    }
    for name in ("general", "personal"):
        report[name] = {
            "correct": 0,
            "abstentions": 0,
            "total": 0,
            "control_total": 0,
            "control_abstentions": 0,
            "correct_by_sign": dict.fromkeys(LABELS, 0),
            "fear_as_vaccine": 0,
        }
    for p in SIGNERS["test"]:
        personal, rows = person_data(folder, heldout, p)
        negative = (
            controls(negatives, [p])
            + controls(negatives, [p], True)
            + other_signs(other, [p], UNSEEN)
        )
        for x, label in rows + [(x, None) for x in negative]:
            matched = personal.predict(x, thresholds)
            for name, guess in (
                ("general", baseline(x)),
                (
                    "personal",
                    [] if matched is None else [VOCAB[1 + LABELS.index(matched)]],
                ),
            ):
                result = report[name]
                if label is None:
                    result["control_total"] += 1
                    result["control_abstentions"] += not guess
                else:
                    correct = guess == [VOCAB[label + 1]]
                    result["total"] += 1
                    result["correct"] += correct
                    result["correct_by_sign"][LABELS[label]] += correct
                    result["abstentions"] += not guess
                    result["fear_as_vaccine"] += label == 2 and VOCAB[4] in guess
    return report


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for field in ("folder", "extra", "heldout", "negatives", "other", "refit"):
        p.add_argument(field, type=Path)
    torch.set_num_threads(1)
    print(json.dumps(evaluate(**vars(p.parse_args())), indent=2))
