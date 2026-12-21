"""Refit the tree component while keeping both previous recurrent encoders."""

import argparse
import json
from pathlib import Path

import torch

from minds_temporal import Ensemble
from train_minds_conv import check_recordings, data, validation_rows
from train_minds_sequences import VOCAB
from train_minds_temporal import calibrate, export_trees, fit


def refit(folder, extra, negatives, other, prior, out):
    training = data(folder, extra, negatives, other, "train")
    validation = data(folder, extra, negatives, other, "validation")
    check_recordings(training + validation)
    state = torch.load(prior, map_location="cpu", weights_only=True)
    if state["glosses"] != VOCAB or len(state["encoders"]) != 2:
        raise ValueError("Expected the previous four-sign ensemble")
    clf = fit([c for c, _ in training], [x for _, rejects in training for x in rejects])
    state["tables"] = [torch.from_numpy(x) for x in export_trees(clf)]
    model = Ensemble(state)
    pos, neg = validation_rows(validation)
    loss, _, switch, bias, signed, rejected = calibrate(
        [(model.emissions(x), ids) for x, ids in pos],
        [(model.emissions(x), []) for x, _ in neg],
    )
    state.update(switch=switch, bias=bias)
    report = {
        "production_ready": False,
        "artificial_sequences": True,
        "validation_loss": loss,
        "switch": switch,
        "bias": bias,
        "validation": signed,
        "negative_validation": rejected,
    }
    out.mkdir(exist_ok=True, parents=True)
    torch.save(state, out / "refit.pt")
    (out / "refit.json").write_text(json.dumps(report, indent=2))
    print(report)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    for field in ("folder", "extra", "negatives", "other", "prior"):
        parser.add_argument(field, type=Path)
    parser.add_argument("--out", type=Path, required=True)
    torch.set_num_threads(1)
    refit(**vars(parser.parse_args()))
