"""Paired comparison. No updates or model selection on the test set."""

import argparse
import json
from pathlib import Path

import torch

from evaluate_minds_temporal import summarize
from minds_conv import Decoder
from minds_temporal import Ensemble
from train_minds_conv import UNSEEN, other_signs
from train_minds_sequences import SIGNERS, VOCAB, load_clips
from train_minds_temporal import controls, sequence_data, single_data


def singles(rows, model):
    confusion = {label: {"correct": 0, "empty": 0, "other": 0} for label in VOCAB[1:]}
    for x, ids in rows:
        label = VOCAB[ids[0]]
        guess = model(x)
        key = "correct" if guess == [label] else "empty" if not guess else "other"
        confusion[label][key] += 1
        if key == "other":
            predicted = "+".join(guess)
            errors = confusion[label].setdefault("errors", {})
            errors[predicted] = errors.get(predicted, 0) + 1
    return confusion


@torch.inference_mode()
def evaluate(folder, heldout, negatives, other, prior, new, refit):
    models = {}
    for name, path, cls in (
        ("v3", prior, Ensemble),
        ("conv", new, Decoder),
        ("refit", refit, Ensemble),
    ):
        state = torch.load(path, map_location="cpu", weights_only=True)
        if state["glosses"] != VOCAB or state["features"] != 186:
            raise ValueError("Unexpected model vocabulary or feature count")
        models[name] = cls(state)
    test = SIGNERS["test"]
    first = [load_clips(folder, p) for p in test]
    extra = [load_clips(heldout, p, (4, 5)) for p in test]
    if any(
        len(clips) != size
        for people, size in ((first, 3), (extra, 2))
        for person in people
        for clips in person.values()
    ):
        raise ValueError("Incomplete evaluation set")
    tasks = {
        "original_sequences": sequence_data(first, 97),
        "extra_sequences": sequence_data(extra, 2026),
        "extra_singles": single_data(extra),
        "known_controls": [(x, []) for x in controls(negatives, test)],
        "unseen_controls": [(x, []) for x in controls(negatives, test, True)],
        "fresh_controls": [(x, []) for x in other_signs(other, test, UNSEEN)],
    }
    report = {"production_ready": False, "artificial_sequences": True}
    for task, rows in tasks.items():
        report[task] = {name: summarize(rows, model) for name, model in models.items()}
    report["all_isolated_by_class"] = {
        name: singles(single_data(first + extra), model)
        for name, model in models.items()
    }
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("folder", "heldout", "negatives", "other", "prior", "new", "refit"):
        parser.add_argument(field, type=Path)
    torch.set_num_threads(1)
    print(json.dumps(evaluate(**vars(parser.parse_args())), indent=2))
