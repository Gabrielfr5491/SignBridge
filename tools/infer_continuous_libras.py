"""Decode ordered, pre-segmented turns locally. No translation or speaker detection."""
import argparse
import json
from pathlib import Path

import numpy as np
import torch

from train_continuous_libras import FEATURES, ContinuousCTC, decode


@torch.inference_mode()
def infer(checkpoint, turns):
    state = torch.load(checkpoint, map_location="cpu", weights_only=True)
    vocab = state["glosses"]
    if state["features"] != FEATURES or not vocab or vocab[0] != "<blank>":
        raise ValueError("Incompatible continuous checkpoint")
    predict = None
    if state.get("architecture") == "minds_conv_v1":
        from minds_conv import Decoder
        predict = Decoder(state)
    elif state.get("architecture") == "temporal_forest_v1":
        from minds_temporal import Ensemble
        predict = Ensemble(state)
    else:
        model = ContinuousCTC(len(vocab))
        model.load_state_dict(state["state_dict"])
        model.eval()
    output = []
    for index, file in enumerate(turns, 1):
        frames = np.load(file, allow_pickle=False)
        if frames.ndim != 2 or frames.shape[1] != FEATURES or not 8 <= len(frames) <= 1800:
            raise ValueError("Expected (8..1800, 186) per turn")
        x = torch.tensor(frames, dtype=torch.float32)
        if not torch.isfinite(x).all():
            raise ValueError("Non-finite landmarks")
        if predict is not None:
            glosses = predict(frames)
        else:
            logp = model(x.unsqueeze(0), torch.tensor([len(x)]))
            glosses = decode(logp[0].argmax(-1).tolist(), vocab)
        output.append({"turn": index, "glosses": glosses})
    return {"research_only": True, "artificial_sequences": state.get("artificial_sequences", False),
            "turns": output}


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("checkpoint", type=Path)
    p.add_argument("turns", type=Path, nargs="+")
    args = p.parse_args()
    print(json.dumps(infer(args.checkpoint, args.turns), ensure_ascii=False, indent=2))
