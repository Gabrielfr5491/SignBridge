"""Fit temporal convolutions with speed augmentation and negative controls."""

import argparse
import hashlib
import json
import random
from pathlib import Path

import numpy as np
import torch
from torch.nn.utils.rnn import pad_sequence

from minds_conv import TemporalNet, features
from minds_temporal import Ensemble
from train_minds_sequences import SIGNERS, VOCAB, load_clips
from train_minds_temporal import calibrate, controls, metrics, sequence_data

BACKGROUND = ("11Conhecer", "20Vontade")
UNSEEN = ("03Amarelo", "06Bala", "12Espelho", "18Sapo")


def other_signs(folder, people, names):
    return [
        np.load(folder / f"{name}Sinalizador{person}-1.npy", allow_pickle=False)
        for person in people
        for name in names
    ]


def data(folder, extra, negatives, other, split, original_only=False):
    if split not in ("train", "validation"):
        raise ValueError("Only training and validation are permitted here")
    result = []
    for signer in SIGNERS[split]:
        clips = load_clips(folder, signer)
        if split == "train" and original_only:
            if any(len(takes) != 3 for takes in clips.values()):
                raise ValueError("Expected three original takes")
            result.append((clips, controls(negatives, [signer])))
            continue
        additional = load_clips(extra, signer, (4, 5))
        for idx in clips:
            if len(clips[idx]) != 3 or len(additional[idx]) != 2:
                raise ValueError("Expected five takes of each known class")
            clips[idx].extend(additional[idx])
        rejects = controls(negatives, [signer]) + other_signs(
            other, [signer], BACKGROUND
        )
        result.append((clips, rejects))
    return result


def check_recordings(people):
    seen = set()
    for clips, rejects in people:
        for x in [a.numpy() for v in clips.values() for a in v] + rejects:
            if (
                x.ndim != 2
                or x.shape[1] != 186
                or len(x) < 8
                or not np.isfinite(x).all()
            ):
                raise ValueError("Invalid recording")
            fingerprint = hashlib.sha256(
                np.asarray(x, dtype=np.float32).tobytes()
            ).digest()
            if fingerprint in seen:
                raise ValueError("Duplicate recording")
            seen.add(fingerprint)


def stretch(x, n):
    return x[np.linspace(0, len(x) - 1, n).round().astype(int)]


def training_row(person, rng):
    clips, negatives = person
    chunks = []
    targets = []
    speed = rng.uniform(0.8, 2.4)
    for _ in range(rng.randint(1, 4)):
        idx = rng.randrange(len(VOCAB))
        x = rng.choice(clips[idx]).numpy() if idx else rng.choice(negatives)
        length = max(9, min(60, round(len(x) * speed * rng.uniform(0.8, 1.2))))
        y = stretch(x, length)
        # Small shifts simulate variation in shoulder-relative tracking.
        y[:, :12] += np.tile([rng.gauss(0, 0.05) for _ in range(3)], 4)
        if rng.random() < 0.3:
            side = rng.choice([12, 73])
            alter = y[:, 85 - side] == 1
            y[alter, side : side + 61] = 0
        chunks.append(y)
        label = np.zeros(length, dtype=np.int64)
        if idx:
            edge = max(1, round(0.2 * length))
            label[edge:-edge] = idx
        targets.append(label)
    return torch.from_numpy(features(np.concatenate(chunks))), torch.from_numpy(
        np.concatenate(targets)
    )


def validation_rows(validation):
    # Slow versions exercise longer durations without using test signers.
    positive = sequence_data([p for p, _ in validation], 73)
    positive += [(stretch(x, 2 * len(x)), ids) for x, ids in positive]
    negative = [(x, []) for _, clips in validation for x in clips]
    negative += [(stretch(x, 2 * len(x)), []) for x, _ in negative]
    return positive, negative


def make_batch(rows):
    x, y = zip(*rows)
    return (
        pad_sequence(x, batch_first=True),
        torch.tensor(list(map(len, x))),
        pad_sequence(y, batch_first=True, padding_value=-100),
    )


@torch.inference_mode()
def emissions(model, batch, rows):
    model.eval()
    frames, lengths, _ = batch
    p = model(frames, lengths).softmax(-1).numpy()
    return [(scores[: len(x)], ids) for scores, (x, ids) in zip(p, rows)]


def train_member(seed, training, batch, rows, positive_count, steps):
    torch.manual_seed(seed)
    rng = random.Random(seed)
    model = TemporalNet(batch[0].shape[-1], len(VOCAB))
    optimizer = torch.optim.AdamW(model.parameters(), lr=0.002)
    scheduler = torch.optim.lr_scheduler.CosineAnnealingLR(
        optimizer, steps, eta_min=0.00015
    )
    best = None
    for step in range(1, steps + 1):
        model.train()
        x, lengths, targets = make_batch(
            [training_row(rng.choice(training), rng) for _ in range(20)]
        )
        logits = model(x, lengths).transpose(1, 2)
        loss = torch.nn.functional.cross_entropy(logits, targets, label_smoothing=0.04)
        if not torch.isfinite(loss):
            raise ValueError("Invalid loss")
        optimizer.zero_grad()
        loss.backward()
        torch.nn.utils.clip_grad_norm_(model.parameters(), 2.0)
        optimizer.step()
        scheduler.step()
        if step % 40 and step != steps:
            continue
        out = emissions(model, batch, rows)
        pos = metrics(out[:positive_count], 3, 0.0)
        neg = metrics(out[positive_count:], 3, 0.0)
        key = (
            pos["gloss_error_rate"] + 1 - neg["empty"] / neg["samples"],
            -pos["exact"],
        )
        if best is None or key < best[0]:
            best = (
                key,
                step,
                {k: v.detach().clone() for k, v in model.state_dict().items()},
                out,
            )
        print(seed, step, round(loss.item(), 3), pos["exact"], neg["empty"], flush=True)
    return best


def train(
    folder, extra, negatives, other, out, steps=320, prior=None, original_only=False
):
    if steps < 1:
        raise ValueError("Positive steps required")
    torch.set_num_threads(1)
    training = data(folder, extra, negatives, other, "train", original_only)
    validation = data(folder, extra, negatives, other, "validation")
    check_recordings(training + validation)
    pos, neg = validation_rows(validation)
    rows = pos + neg
    batch = make_batch(
        [
            (torch.from_numpy(features(x)), torch.zeros(len(x), dtype=torch.long))
            for x, _ in rows
        ]
    )
    seeds = [42, 73, 109]
    members = [
        train_member(seed, training, batch, rows, len(pos), steps) for seed in seeds
    ]
    mixed = [
        (np.mean([m[3][i][0] for m in members], axis=0), ids)
        for i, (_, ids) in enumerate(rows)
    ]
    selected = calibrate(mixed[: len(pos)], mixed[len(pos) :])
    prior_state = None
    validation_scores = {"conv": selected[0]}
    if prior is not None:
        old = torch.load(prior, map_location="cpu", weights_only=True)
        if old["glosses"] != VOCAB or old["features"] != 186:
            raise ValueError("Incompatible earlier model")
        previous = Ensemble(old)
        reference = [(previous.emissions(x), ids) for x, ids in rows]
        prev_pos = metrics(reference[: len(pos)], old["switch"], old["bias"])
        prev_neg = metrics(reference[len(pos) :], old["switch"], old["bias"])
        validation_scores["v3"] = prev_pos["gloss_error_rate"] + (
            1 - prev_neg["empty"] / prev_neg["samples"]
        )
        combined = [(0.5 * (a + b), ids) for (a, ids), (b, _) in zip(mixed, reference)]
        joint = calibrate(combined[: len(pos)], combined[len(pos) :])
        validation_scores["joint"] = joint[0]
        if joint[:2] < selected[:2]:
            selected = joint
            prior_state = old
    _, _, switch, bias, signed, rejected = selected
    state = {
        "architecture": "minds_conv_v1",
        "glosses": VOCAB,
        "features": 186,
        "networks": [m[2] for m in members],
        "width": batch[0].shape[-1],
        "switch": switch,
        "bias": bias,
        "research_only": True,
        "artificial_sequences": True,
    }
    if prior_state is not None:
        state["prior"] = prior_state
    report = {
        "training_clips": sum(
            sum(map(len, clips.values())) + len(negatives)
            for clips, negatives in training
        ),
        "original_only": original_only,
        "validation_scores": validation_scores,
        "selected": "joint" if prior_state is not None else "conv",
        "improves_validation_objective": selected[0]
        < validation_scores.get("v3", float("inf")),
        "production_ready": False,
        "artificial_sequences": True,
        "seeds": seeds,
        "steps_per_seed": steps,
        "selected_steps": [m[1] for m in members],
        "switch": switch,
        "bias": bias,
        "validation": signed,
        "negative_validation": rejected,
    }
    out.mkdir(exist_ok=True, parents=True)
    torch.save(state, out / "conv.pt")
    (out / "validation.json").write_text(json.dumps(report, indent=2))
    print(report)


if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    for field in ("folder", "extra", "negatives", "other"):
        p.add_argument(field, type=Path)
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--original-only", action="store_true")
    p.add_argument("--prior", type=Path)
    p.add_argument("--steps", type=int, default=320)
    train(**vars(p.parse_args()))
