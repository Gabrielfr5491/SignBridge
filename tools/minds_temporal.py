"""Offline decoder for the small MINDS vocabulary. Uses numeric tables only."""

import numpy as np


def motion_features(frames):
    """Arm positions, wrist relation and finger geometry in the browser layout."""
    x = np.asarray(frames, dtype=np.float32)
    if x.ndim != 2 or x.shape[1] != 186 or not np.isfinite(x).all():
        raise ValueError("Expected finite 186-dimensional frames")
    arms = x[:, :12].reshape(-1, 4, 3)
    delta = arms[:, 2] - arms[:, 3]
    parts = [
        x[:, :12],
        delta,
        np.linalg.norm(delta, axis=1, keepdims=True),
        arms[:, 2] - arms[:, 0],
        arms[:, 3] - arms[:, 1],
    ]
    for start in (12, 73):
        h = x[:, start + 1 : start + 61].reshape(-1, 20, 3)
        tips = h[:, 3::4]
        extended = np.linalg.norm(tips - h[:, ::4], axis=2)
        spread = np.linalg.norm(tips[:, 1:] - tips[:, :-1], axis=2)
        thumb = np.linalg.norm(tips[:, 1:] - tips[:, :1], axis=2)
        parts.extend(
            [
                x[:, start : start + 1],
                tips.reshape(len(x), -1),
                np.linalg.norm(tips, axis=2),
                extended,
                spread,
                thumb,
            ]
        )
    # Speed is local to the turn. Do not assume boundaries between signs.
    smooth = np.pad(x[:, 6:12], ((2, 2), (0, 0)), mode="edge")
    parts.extend([smooth[4:] - smooth[:-4], np.abs(smooth[4:] - smooth[:-4])])
    return np.concatenate(parts, axis=1)


def probabilities(tables, x):
    """Traverse all trees without deserializing a Python estimator."""
    roots, left, right, feature, threshold, value = tables
    indices = np.broadcast_to(roots[:, None], (len(roots), len(x))).copy()
    rows = np.arange(len(x))[None, :]
    for _ in range(32):
        branch = left[indices] >= 0
        if not branch.any():
            return value[indices].mean(axis=0)
        smaller = x[rows, feature[indices]] <= threshold[indices]
        indices = np.where(
            branch, np.where(smaller, left[indices], right[indices]), indices
        )
    raise ValueError("Unexpected tree depth")


def temporal_decode(probs, switch, bias):
    """Viterbi path with a cost per sign onset and an explicit blank state."""
    scores = np.log(np.maximum(probs, 1e-6))
    scores[:, 1:] -= bias
    classes = scores.shape[1]
    transitions = np.zeros((classes, classes))
    transitions[:, 1:] = -switch
    np.fill_diagonal(transitions, 0)
    best = np.full(classes, -np.inf)
    best[0] = 0
    back = []
    for emission in scores:
        paths = best[:, None] + transitions
        back.append(paths.argmax(axis=0))
        best = paths.max(axis=0) + emission
    last = int(best.argmax())
    ids = []
    for step in reversed(back):
        previous = int(step[last])
        if last and previous != last:
            ids.append(last)
        last = previous
    return ids[::-1]


class Ensemble:
    """Average independent frame scores before decoding a single path."""

    def __init__(self, state):
        import torch

        from train_continuous_libras import ContinuousCTC

        self.torch = torch
        self.state = state
        self.tables = [array.numpy() for array in state["tables"]]
        self.models = []
        for weights in state.get("encoders", []):
            model = ContinuousCTC(len(state["glosses"]))
            model.load_state_dict(weights)
            self.models.append(model.eval())

    def emissions(self, frames):
        scores = probabilities(self.tables, motion_features(frames))
        if not self.models:
            return scores
        torch = self.torch
        with torch.inference_mode():
            x = torch.as_tensor(frames, dtype=torch.float32)[None]
            lengths = torch.tensor([len(frames)])
            for model in self.models:
                scores += model(x, lengths)[0].exp().numpy()
        return scores / (1 + len(self.models))

    def __call__(self, frames):
        ids = temporal_decode(
            self.emissions(frames), self.state["switch"], self.state["bias"]
        )
        return [self.state["glosses"][idx] for idx in ids]
