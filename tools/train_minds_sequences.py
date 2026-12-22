"""Offline CTC pilot on artificial sequences of authorized MINDS isolated clips.

Each sequence belongs to one signer. No generated sequence represents an
annotated Libras utterance. Never mix these rows into a natural test set.
"""
import argparse
import hashlib
import itertools
import json
import random
from pathlib import Path

import numpy as np
import torch
from torch.nn.utils.rnn import pad_sequence

from train_continuous_libras import (
    FEATURES,
    ContinuousCTC,
    collate,
    decode,
    edit_distance,
)

CLASSES = ("08Banheiro", "10Cinco", "16Medo", "19Vacina")
VOCAB = ["<blank>", "NOUN_BATHROOM", "NUM_FIVE", "NOUN_FEAR", "NOUN_VACCINE"]
SIGNERS = {"train": ("01", "02", "05", "06", "08"), "validation": ("10",), "test": ("11", "12")}


def load_clips(directory, signer, repetitions=(1, 2, 3)):
    clips = {}
    for idx, label in enumerate(CLASSES, 1):
        rows = []
        for rep in repetitions:
            file = directory / f"{label}Sinalizador{signer}-{rep}.npy"
            if file.exists():
                x = np.load(file, allow_pickle=False)
                if x.ndim != 2 or x.shape[1] != FEATURES or len(x) < 8 or not np.isfinite(x).all():
                    raise ValueError(f"Invalid clip: {file}")
                rows.append(torch.tensor(x, dtype=torch.float32))
        if not rows:
            raise ValueError(f"Missing class {label} for signer {signer}")
        clips[idx] = rows
    return clips


def compose(clips, labels, rng, augment=False, varied_tempo=False):
    chunks, alignment = [], []
    for idx in labels:
        x = rng.choice(clips[idx])
        if augment:
            n = rng.randint(10, 55 if varied_tempo else 24)
            x = x[torch.linspace(0, len(x) - 1, n).round().long()]
            # Simulate intermittent loss of a hand during training only.
            if varied_tempo and rng.random() < 0.3:
                start = rng.randrange(n - 3)
                hand = rng.choice((12, 73))
                other = 73 if hand == 12 else 12
                block = x[start:start + 4]
                block[block[:, other] == 1, hand:hand + 61] = 0
        # Weak auxiliary labels only. Encourage blank at the ends of each clip.
        margin = max(1, len(x) // 5)
        alignment.extend([0] * margin + [idx] * (len(x) - 2 * margin) + [0] * margin)
        chunks.append(x)
    return torch.cat(chunks), torch.tensor(alignment), labels


def examples(clips, rng, count, augment=False, varied_tempo=False):
    rows = []
    for person in clips:
        for i in range(count):
            labels = [rng.choice(list(person)) for _ in range(2 + i % 3)]
            rows.append(compose(person, labels, rng, augment, varied_tempo))
    return rows


@torch.inference_mode()
def score(model, people, seed):
    rows = examples(people, random.Random(seed), 48)
    model.eval()
    exact = errors = total = empty = repeated = repeat_exact = 0
    by_size = {n: {"total": 0, "exact": 0} for n in (2, 3, 4)}
    for start in range(0, len(rows), 16):
        x, lengths, targets = collate([(x, ids) for x, _, ids in rows[start:start + 16]])
        outputs = model(x, lengths).argmax(-1)
        for result, length, ids in zip(outputs, lengths, targets):
            expected = [VOCAB[i] for i in ids]
            guess = decode(result[:int(length)].tolist(), VOCAB)
            correct = guess == expected
            errors += edit_distance(expected, guess)
            total += len(ids)
            exact += correct
            empty += not guess
            by_size[len(ids)]["total"] += 1
            by_size[len(ids)]["exact"] += correct
            if any(i == j for i, j in itertools.pairwise(ids)):
                repeated += 1
                repeat_exact += correct
    return {"sequences": len(rows), "exact": exact, "glosses": total, "edits": errors,
            "exact_sequence_rate": exact / len(rows), "gloss_error_rate": errors / total,
            "empty_outputs": empty, "by_length": by_size,
            "adjacent_repeats": {"total": repeated, "exact": repeat_exact}}


def train_pilot(directory, out, epochs=25, varied_tempo=False):
    torch.manual_seed(42)
    torch.set_num_threads(2)
    rng = random.Random(42)
    data = {s: [load_clips(directory, person) for person in people] for s, people in SIGNERS.items()}
    # A mislabeled copy of a recording could defeat the signer split.
    seen = set()
    for people in data.values():
        for person in people:
            for clips in person.values():
                for clip in clips:
                    digest = hashlib.sha256(clip.numpy().tobytes()).digest()
                    if digest in seen:
                        raise ValueError("Duplicate landmark sequence")
                    seen.add(digest)
    model = ContinuousCTC(len(VOCAB))
    optimizer = torch.optim.AdamW(model.parameters(), lr=0.002)
    ctc = torch.nn.CTCLoss()
    best = float("inf")
    out.mkdir(parents=True, exist_ok=True)
    if epochs < 1:
        raise ValueError("Positive epoch count required")
    for epoch in range(1, epochs + 1):
        model.train()
        rows = examples(data["train"], rng, 24, augment=True, varied_tempo=varied_tempo)
        rng.shuffle(rows)
        for i in range(0, len(rows), 16):
            clips, weak, labels = zip(*rows[i:i + 16])
            lengths = torch.tensor(list(map(len, clips)))
            target_lengths = torch.tensor(list(map(len, labels)))
            targets = torch.tensor([idx for label in labels for idx in label])
            x = pad_sequence(clips, batch_first=True)
            logp = model(x, lengths)
            loss = (0.0 if epoch <= 8 else 0.05) * ctc(logp.transpose(0, 1), targets, lengths, target_lengths)
            align = pad_sequence(weak, batch_first=True, padding_value=-100)
            loss += torch.nn.functional.nll_loss(logp.transpose(1, 2), align)
            if not torch.isfinite(loss):
                raise ValueError("Non-finite loss")
            optimizer.zero_grad()
            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 2.0)
            optimizer.step()
        validation = score(model, data["validation"], 73)
        print(epoch, validation["gloss_error_rate"], flush=True)
        if validation["gloss_error_rate"] < best:
            best = validation["gloss_error_rate"]
            candidate = {"state_dict": {k: v.detach().clone() for k, v in model.state_dict().items()},
                         "features": FEATURES, "glosses": VOCAB, "epoch": epoch,
                         "research_only": True, "artificial_sequences": True}
    model.load_state_dict(candidate["state_dict"])
    report = {
        "varied_tempo": varied_tempo, "production_ready": False, "artificial_sequences": True,
        "source": "MINDS-Libras, Guimarães et al. (2020), doi:10.5281/zenodo.4322984, CC BY 4.0",
        "epoch": candidate["epoch"], "epochs": epochs, "glosses": VOCAB[1:],
        "clips": {s: sum(len(v) for p in group for v in p.values()) for s, group in data.items()},
        "signers": {s: len(group) for s, group in data.items()},
        "validation": score(model, data["validation"], 73),
        "test": score(model, data["test"], 97),
    }
    torch.save(candidate, out / "minds-sequences.pt")
    (out / "metrics.json").write_text(json.dumps(report, indent=2) + "\n", encoding="utf-8")
    print(json.dumps(report, indent=2))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--epochs", type=int, default=25)
    parser.add_argument("--varied-tempo", action="store_true",
                        help="Train with 10–55 frames per sign and brief hand tracking gaps")
    args = parser.parse_args()
    train_pilot(args.directory, args.out, args.epochs, args.varied_tempo)
