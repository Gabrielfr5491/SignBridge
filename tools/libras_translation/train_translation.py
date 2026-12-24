"""Trains the network that says a Portuguese sentence with the signs of the avatar.

    python tools/libras_translation/train_translation.py --data DIR --out model.pt

`DIR` comes from `prepare_translation.py`. Goes on from `model.pt.state` when it exists. About 7 minutes an epoch on 4 cores.
After changing the sentences or the expressions, `--start OLD --epochs 2 --rate 6e-4` takes an earlier round, with its model.pt
and its lexicon.pkl, as the beginning.
"""

from __future__ import annotations

import argparse
import pickle
import random
import time
from collections.abc import Sequence
from pathlib import Path

import numpy as np
import torch
from candidates import SLOTS
from dataset import RARE_SIGN
from picker import Picker
from torch.nn import functional as F

# How often a sentence of each kind is read in an epoch. The site hears conversations; the corpus is mostly government text.
TIMES = {0: 0.7, 1: 1.0, 2: 2.0, 3: 1.5}


class Examples:
    def __init__(self, path: Path):
        with open(path, "rb") as file:
            data = pickle.load(file)  # written by prepare_translation.py on this machine
        self.signs = torch.from_numpy(data["ids"]).long()
        self.features = torch.from_numpy(data["features"])
        self.parts = {part: data[part] for part in ("train", "service", "dev", "test")}

    def batch(self, rows: Sequence[tuple], word_dropout: float = 0.0):
        """What `Picker` reads, and the accepted picks as (sentence, step, score) triples."""
        b, n, m = len(rows), max(len(row[0]) for row in rows), max(len(row[4]) for row in rows) + 1
        words, shapes = torch.zeros(b, n, dtype=torch.long), torch.zeros(b, n, dtype=torch.long)
        letters = torch.zeros(b, n, rows[0][1].shape[1], dtype=torch.long)
        at = torch.full((b, n + 1), -1, dtype=torch.long)
        picked, accepted = torch.zeros(b, m, dtype=torch.long), []
        for i, (ids, grams, shape, kinds, targets, _) in enumerate(rows):
            size = len(ids)
            words[i, :size], letters[i, :size] = torch.from_numpy(ids), torch.from_numpy(grams)
            shapes[i, :size], at[i, : size + 1] = torch.from_numpy(shape), torch.from_numpy(kinds)
            for step, places in enumerate(targets):
                picked[i, step + 1] = places[0] + 1
                accepted += [(i, step, place) for place in places]
            accepted.append((i, len(targets), (n + 1) * SLOTS))
        if word_dropout:
            words = words.masked_fill(torch.rand(words.shape) < word_dropout, 0)
        signs = self.signs[at.clamp(min=0)].masked_fill((at < 0)[:, :, None], 0)
        features = self.features[at.clamp(min=0)].float() / 255
        return (words, letters, shapes, signs, features, at[:, 1:] >= 0), picked, torch.tensor(accepted)


def loss_of(net: Picker, batch, smooth: float = 0.05) -> tuple[torch.Tensor, int]:
    """Any accepted place counts: the network may say MÉDICO from "doutor" or from "médico"."""
    inputs, picked, accepted = batch
    with torch.autocast("cpu", torch.bfloat16):
        scores = net.decode(net.encode(*inputs), picked, inputs[-1])
    sentence, step, place = accepted.unbind(1)
    real = torch.zeros(picked.shape, dtype=torch.bool)
    real[sentence, step] = True
    row = torch.full(picked.shape, -1)
    row[real] = torch.arange(int(real.sum()))
    logits = scores[real].float()
    chance = F.log_softmax(logits, -1)
    of = row[sentence, step]
    found = chance[of, place]
    best = torch.full((len(logits),), -1e9).scatter_reduce(0, of, found, "amax").detach()
    loss = -(best + torch.zeros(len(logits)).index_add(0, of, (found - best[of]).exp()).log())
    if smooth:
        possible = logits > -9e3
        even = -chance.masked_fill(~possible, 0).sum(1) / possible.sum(1)
        loss = (1 - smooth) * loss + smooth * even
    return loss.mean(), len(logits)


def batches(rows: Sequence[tuple], room: int, shuffle: bool = True) -> list[list[tuple]]:
    """Sentences of about the same length together, `room` words and signs a batch."""
    size = [len(row[0]) + len(row[4]) + 1 for row in rows]
    order = sorted(range(len(rows)), key=lambda i: size[i] + (random.random() * 4 if shuffle else 0))
    out, now, longest = [], [], 0
    for i in order:
        if now and max(longest, size[i]) * (len(now) + 1) > room:
            out.append(now)
            now, longest = [], 0
        now.append(rows[i])
        longest = max(longest, size[i])
    out.append(now)
    if shuffle:
        random.shuffle(out)
    return out


def epoch_of(rows: Sequence[tuple], rng: random.Random) -> list[tuple]:
    out = []
    for row in rows:
        times = TIMES[row[5]]
        out += [row] * (int(times) + (rng.random() < times % 1))
    return out


@torch.no_grad()
def dev_loss(net: Picker, examples: Examples, rows: Sequence[tuple], room: int) -> float:
    total = count = 0
    for group in batches(rows, room, shuffle=False):
        loss, size = loss_of(net, examples.batch(group), smooth=0)
        total, count = total + loss.item() * size, count + size
    return total / count


def carry_over(weights: dict[str, torch.Tensor], before: dict, now: dict) -> dict[str, torch.Tensor]:
    """The weights of an earlier round, `before`, for the words and the signs that the lexicon has `now`."""
    of_name = {before["names"][sign]: at for sign, at in before["vocabulary"].signs.items()}
    signs = {at: of_name.get(now["names"][sign], RARE_SIGN) for sign, at in now["vocabulary"].signs.items()}
    words = {at: before["vocabulary"].words.get(word, 0) for word, at in now["vocabulary"].words.items()}
    moved = dict(weights)
    for name, places in (("word.weight", words), ("sign.weight", signs)):
        moved[name] = weights[name][[places.get(at, at) for at in range(max(places) + 1)]]
    return moved


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--start", type=Path, help="the folder of an earlier round")
    parser.add_argument("--epochs", type=int, default=9)
    parser.add_argument("--room", type=int, default=6000)
    parser.add_argument("--rate", type=float, default=1.2e-3)
    parser.add_argument("--threads", type=int, default=4)
    parser.add_argument("--steps", type=int, default=0, help="stop after this many steps, to try things out")
    args = parser.parse_args()
    torch.set_num_threads(args.threads)
    torch.manual_seed(0)
    random.seed(0)
    np.random.seed(0)

    examples = Examples(args.data / "examples.pkl")
    with open(args.data / "lexicon.pkl", "rb") as file:
        lexicon = pickle.load(file)
    vocabulary = lexicon["vocabulary"]
    rows = examples.parts["train"] + examples.parts["service"]
    net = Picker(len(vocabulary.words) + 1, len(vocabulary.signs) + 3)
    if args.start:
        with open(args.start / "lexicon.pkl", "rb") as file:
            net.load_state_dict(carry_over(torch.load(args.start / "model.pt")["weights"], pickle.load(file), lexicon))
    print(f"{sum(p.numel() for p in net.parameters()) / 1e6:.1f} M weights", flush=True)
    optimizer = torch.optim.AdamW(net.parameters(), lr=args.rate, betas=(0.9, 0.98), weight_decay=0.01)
    smooth = {name: value.detach().clone() for name, value in net.state_dict().items()}  # the average that is kept
    first_epoch = step = 0
    state_path = args.out.with_name(args.out.name + ".state")
    if state_path.exists():
        state = torch.load(state_path)
        net.load_state_dict(state["net"])
        optimizer.load_state_dict(state["optimizer"])
        smooth, first_epoch, step = state["smooth"], state["epoch"], state["step"]
        print(f"goes on from epoch {first_epoch}", flush=True)
    total = args.steps or args.epochs * len(batches(epoch_of(rows, random.Random(0)), args.room))
    start = time.time()
    for epoch in range(first_epoch, args.epochs):
        for group in batches(epoch_of(rows, random.Random(epoch)), args.room):
            for part in optimizer.param_groups:
                part["lr"] = args.rate * min(1, (step + 1) / 500) * max(0.02, 1 - step / total)
            net.train()
            loss, _ = loss_of(net, examples.batch(group, 0.08))
            optimizer.zero_grad(set_to_none=True)
            loss.backward()
            torch.nn.utils.clip_grad_norm_(net.parameters(), 1.0)
            optimizer.step()
            step += 1
            keep = min(0.999, (step + 1) / (step + 10))
            with torch.no_grad():
                for name, value in net.state_dict().items():
                    smooth[name].lerp_(value, 1 - keep) if value.is_floating_point() else smooth[name].copy_(value)
            if step % 100 == 0 or step in {5, 20}:
                print(f"{step}/{total} {loss.item():.3f} {(time.time() - start) / 60:.1f} min", flush=True)
            if step == args.steps:
                return
        now = {name: value.clone() for name, value in net.state_dict().items()}
        net.load_state_dict(smooth)
        net.eval()
        print(f"epoch {epoch + 1}: dev {dev_loss(net, examples, examples.parts['dev'], args.room):.4f}", flush=True)
        torch.save({"sizes": net.sizes, "weights": net.state_dict()}, args.out)
        net.load_state_dict(now)
        state = {"net": now, "optimizer": optimizer.state_dict(), "smooth": smooth, "epoch": epoch + 1, "step": step}
        torch.save(state, state_path)


if __name__ == "__main__":
    main()
