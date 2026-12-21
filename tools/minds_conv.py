"""Small temporal network for the offline MINDS pilot."""

import numpy as np
import torch
from torch import nn

from minds_temporal import Ensemble, motion_features, temporal_decode


def features(x):
    # Use momentary geometry plus face activation. Do not mark clip boundaries.
    return np.concatenate((motion_features(x), x[:, 134:]), axis=1).astype(np.float32)


class TemporalNet(nn.Module):
    def __init__(self, width, classes):
        super().__init__()
        self.project = nn.Linear(width, 64)
        self.layers = nn.ModuleList(
            [
                nn.Sequential(nn.LayerNorm(64), nn.GELU(), nn.Dropout(0.15))
                for _ in range(4)
            ]
        )
        self.convs = nn.ModuleList(
            [nn.Conv1d(64, 64, 5, dilation=d, padding=2 * d) for d in (1, 2, 4, 1)]
        )
        self.classify = nn.Sequential(nn.LayerNorm(64), nn.Linear(64, classes))

    def forward(self, frames, lengths):
        valid = (torch.arange(frames.shape[1])[None, :] < lengths[:, None]).unsqueeze(
            -1
        )
        x = self.project(frames)
        for layer, conv in zip(self.layers, self.convs):
            y = layer(x).masked_fill(~valid, 0)
            x = x + conv(y.transpose(1, 2)).transpose(1, 2)
        return self.classify(x)


class Decoder:
    def __init__(self, state):
        self.vocab = state["glosses"]
        self.switch = state["switch"]
        self.bias = state["bias"]
        self.prior = None
        if "prior" in state:
            if state["prior"]["glosses"] != self.vocab:
                raise ValueError("Different class order")
            self.prior = Ensemble(state["prior"])
        self.networks = []
        for weights in state["networks"]:
            net = TemporalNet(state["width"], len(self.vocab))
            net.load_state_dict(weights)
            self.networks.append(net.eval())
        if not self.networks:
            raise ValueError("No temporal networks in checkpoint")

    @torch.inference_mode()
    def emissions(self, frames):
        x = torch.from_numpy(features(frames))[None]
        lengths = torch.tensor([len(frames)])
        probs = (
            torch.stack([net(x, lengths)[0].softmax(-1) for net in self.networks])
            .mean(0)
            .numpy()
        )

        if self.prior is not None:
            probs = 0.5 * (probs + self.prior.emissions(frames))
        return probs

    def __call__(self, frames):
        ids = temporal_decode(self.emissions(frames), self.switch, self.bias)
        return [self.vocab[i] for i in ids]
