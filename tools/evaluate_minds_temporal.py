"""Paired offline comparison on the two held-out MINDS signers."""

import argparse
import json
from pathlib import Path

import torch

from minds_temporal import Ensemble
from train_continuous_libras import ContinuousCTC, decode, edit_distance
from train_minds_sequences import SIGNERS, VOCAB, load_clips
from train_minds_temporal import controls, sequence_data, single_data


def summarize(rows, infer):
    exact = mistakes = tokens = empty = 0
    for x, ids in rows:
        expected = [VOCAB[i] for i in ids]
        guess = infer(x)
        exact += expected == guess
        mistakes += edit_distance(expected, guess)
        tokens += len(ids)
        empty += not guess
    return {
        "samples": len(rows),
        "exact": exact,
        "empty": empty,
        "edits": mistakes,
        "reference_signs": tokens,
        "gloss_error_rate": mistakes / tokens if tokens else None,
    }


@torch.inference_mode()
def evaluate(folder, heldout, negatives, reference, candidate):
    previous = torch.load(reference, map_location="cpu", weights_only=True)
    state = torch.load(candidate, map_location="cpu", weights_only=True)
    if previous["glosses"] != VOCAB or state["glosses"] != VOCAB:
        raise ValueError("Incompatible vocabularies")
    model = ContinuousCTC(len(VOCAB))
    model.load_state_dict(previous["state_dict"])
    model.eval()

    def baseline(x):
        inputs = torch.tensor(x, dtype=torch.float32).unsqueeze(0)
        scores = model(inputs, torch.tensor([len(x)]))
        return decode(scores[0].argmax(-1).tolist(), VOCAB)

    ensemble = Ensemble(state)
    test = SIGNERS["test"]
    first = [load_clips(folder, person) for person in test]
    later = [load_clips(heldout, person, (4, 5)) for person in test]
    if any(
        len(v) != n
        for people, n in [(first, 3), (later, 2)]
        for p in people
        for v in p.values()
    ):
        raise ValueError("Incomplete evaluation set")
    tasks = {
        "original_sequences": sequence_data(first, 97),
        "extra_sequences": sequence_data(later, 2026),
        "extra_singles": single_data(later),
        "known_controls": [(x, []) for x in controls(negatives, test)],
        "unseen_controls": [(x, []) for x in controls(negatives, test, True)],
    }
    report = {"production_ready": False, "artificial_sequences": True}
    for name, rows in tasks.items():
        report[name] = {
            "reference": summarize(rows, baseline),
            "temporal": summarize(rows, ensemble),
        }
    return report


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("folder", "heldout", "negatives", "reference", "candidate"):
        parser.add_argument(field, type=Path)
    args = parser.parse_args()
    torch.set_num_threads(1)
    print(json.dumps(evaluate(**vars(args)), indent=2))
