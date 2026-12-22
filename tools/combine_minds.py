"""Calibrate fixed-weight ensemble on validation only."""

import argparse
import json
from pathlib import Path

import torch

from minds_temporal import Ensemble
from train_minds_sequences import SIGNERS, VOCAB, load_clips
from train_minds_temporal import calibrate, controls, sequence_data


def combine(folder, negatives, forest, encoders, out):
    state = torch.load(forest, map_location="cpu", weights_only=True)
    state["encoders"] = []
    for path in encoders:
        other = torch.load(path, map_location="cpu", weights_only=True)
        if other["glosses"] != VOCAB or other["features"] != 186:
            raise ValueError("Checkpoint does not match MINDS")
        state["encoders"].append(other["state_dict"])
    model = Ensemble(state)
    people = [load_clips(folder, p) for p in SIGNERS["validation"]]
    val = [(model.emissions(x), ids) for x, ids in sequence_data(people, 73)]
    negative = [
        (model.emissions(x), []) for x in controls(negatives, SIGNERS["validation"])
    ]
    _, _, switch, bias, signed, rejected = calibrate(val, negative)
    state.update(switch=switch, bias=bias)
    report = {
        "production_ready": False,
        "artificial_sequences": True,
        "switch": switch,
        "bias": bias,
        "validation": signed,
        "validation_negative": rejected,
    }
    out.mkdir(exist_ok=True, parents=True)
    torch.save(state, out / "ensemble.pt")
    (out / "ensemble.json").write_text(json.dumps(report, indent=2))
    print(report)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for name in ("folder", "negatives", "forest"):
        p.add_argument(name, type=Path)
    p.add_argument("encoders", nargs="+", type=Path)
    p.add_argument("--out", type=Path, required=True)
    torch.set_num_threads(1)
    combine(**vars(p.parse_args()))
