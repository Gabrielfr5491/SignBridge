"""Paired evaluation on new takes of the same two MINDS test signers."""

import argparse
import json
from pathlib import Path

import torch

from train_continuous_libras import FEATURES, ContinuousCTC, decode
from train_minds_sequences import SIGNERS, VOCAB, load_clips, score


@torch.inference_mode()
def evaluate_checkpoint(path, people):
    state = torch.load(path, map_location="cpu", weights_only=True)
    if state["glosses"] != VOCAB or state["features"] != FEATURES:
        raise ValueError("Incompatible MINDS checkpoint")
    net = ContinuousCTC(len(VOCAB))
    net.load_state_dict(state["state_dict"])
    net.eval()
    exact = total = 0
    for person in people:
        for label, clips in person.items():
            for clip in clips:
                result = net(clip.unsqueeze(0), torch.tensor([len(clip)]))
                predicted = decode(result[0].argmax(-1).tolist(), VOCAB)
                exact += predicted == [VOCAB[label]]
                total += 1
    return {
        "epoch": state["epoch"],
        "single_clip": {"exact": exact, "total": total},
        "assembled_sequences": score(net, people, seed=2026),
    }


def compare(folder, baseline, candidate):
    people = [
        load_clips(folder, signer, repetitions=(4, 5)) for signer in SIGNERS["test"]
    ]
    if any(len(clips) != 2 for person in people for clips in person.values()):
        raise ValueError("Both recordings 4 and 5 are required for each class")
    return {
        "production_ready": False,
        "artificial_sequences": True,
        "new_signers": False,
        "repetitions": [4, 5],
        "baseline": evaluate_checkpoint(baseline, people),
        "varied_tempo": evaluate_checkpoint(candidate, people),
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("folder", type=Path)
    parser.add_argument("baseline", type=Path)
    parser.add_argument("candidate", type=Path)
    args = parser.parse_args()
    torch.set_num_threads(2)
    print(json.dumps(compare(args.folder, args.baseline, args.candidate), indent=2))
