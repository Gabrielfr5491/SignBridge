"""Train and evaluate the continuous recognizer on real sentence recordings, one signer held out at a time.

Input is the .npz written by extract_uece_landmarks.py. No checkpoint is chosen by looking at the held-out
signer: the number of epochs is fixed up front and every fold uses the same settings.
"""

from __future__ import annotations

import argparse
import json
import time
from pathlib import Path
from typing import Sequence

import numpy as np
import torch

from libras_sequence import (
    BLANK_TOKEN, Clip, SequenceRecognizer, assert_disjoint_signers, augment, compose, greedy_decode, score,
    with_rest,
)
from uece_sentences import pseudo_glosses


def load_corpus(path: Path) -> list[Clip]:
    with np.load(path, allow_pickle=False) as data:
        frames, ends = data["frames"], data["ends"]
        sentences, signers = data["sentences"].tolist(), data["signers"].tolist()
    starts = np.r_[0, ends[:-1]]
    return [
        Clip(frames[a:b], pseudo_glosses(sentence), signer)
        for a, b, sentence, signer in zip(starts, ends, sentences, signers, strict=True)
        if b - a >= 8
    ]


def batches(clips: Sequence[Clip], size: int, rng: np.random.Generator | None = None):
    """Similar lengths together, so little time is spent on padding."""
    noise = rng.uniform(0.9, 1.1, len(clips)) if rng is not None else np.ones(len(clips))
    order = np.argsort([len(c.frames) * n for c, n in zip(clips, noise)])
    groups = [order[i : i + size] for i in range(0, len(order), size)]
    if rng is not None:
        rng.shuffle(groups)
    return groups


def pad(frames: Sequence[np.ndarray]) -> tuple[torch.Tensor, torch.Tensor]:
    tensors = [torch.from_numpy(np.ascontiguousarray(f)) for f in frames]
    return torch.nn.utils.rnn.pad_sequence(tensors, batch_first=True), torch.tensor([len(f) for f in frames])


def join_sentences(clips: Sequence[Clip], rng: np.random.Generator, count: int) -> list[Clip]:
    """Streams of 2-4 real recordings of the same person with no resting pause between them."""
    by_signer: dict[str, list[Clip]] = {}
    for clip in clips:
        by_signer.setdefault(clip.signer, []).append(clip)
    signers = sorted(by_signer)
    joined = []
    for i in range(count):
        pool = by_signer[signers[i % len(signers)]]
        picks = rng.choice(len(pool), int(rng.integers(2, 5)), replace=False)
        joined.append(compose([pool[p] for p in picks], rng))
    return joined


def rest_clips(clips: Sequence[Clip], rng: np.random.Generator, count: int) -> list[Clip]:
    """A person who is not signing: one resting pose held for 2-12 seconds, with nothing to recognize."""
    picks = rng.choice(len(clips), count, replace=False)
    return [
        Clip(np.repeat(clips[i].frames[[0 if rng.random() < 0.5 else -1]], int(rng.integers(30, 181)), 0), (), clips[i].signer)
        for i in picks
    ]


def vocabulary_of(clips: Sequence[Clip]) -> list[str]:
    return [BLANK_TOKEN, *sorted({g for clip in clips for g in clip.glosses})]


def train(
    clips: Sequence[Clip], vocabulary: Sequence[str], epochs: int, seed: int, width: int = 160,
    batch_size: int = 32, rate: float = 2e-3, joined_share: float = 0.25, rest_share: float = 0.03, log: bool = True,
) -> SequenceRecognizer:
    torch.manual_seed(seed)
    rng = np.random.default_rng(seed)
    index = {gloss: i for i, gloss in enumerate(vocabulary)}
    model = SequenceRecognizer(len(vocabulary), width=width)
    optimizer = torch.optim.AdamW(model.parameters(), lr=rate, weight_decay=0.02)
    per_epoch = len(clips) + int(len(clips) * joined_share) + int(len(clips) * rest_share)
    steps = epochs * -(-per_epoch // batch_size)
    schedule = torch.optim.lr_scheduler.OneCycleLR(optimizer, rate, total_steps=steps, pct_start=0.15)
    for epoch in range(epochs):
        model.train()
        started, total = time.time(), 0.0
        pool = [*clips, *join_sentences(clips, rng, int(len(clips) * joined_share)),
                *rest_clips(clips, rng, int(len(clips) * rest_share))]
        groups = batches(pool, batch_size, rng)
        for group in groups:
            x, lengths = pad([
                augment(with_rest(pool[i].frames, rng) if rng.random() < 0.2 else pool[i].frames, rng) for i in group
            ])
            targets = [torch.tensor([index[g] for g in pool[i].glosses], dtype=torch.long) for i in group]
            loss = torch.nn.functional.ctc_loss(
                model(x, lengths).transpose(0, 1), torch.cat(targets), lengths,
                torch.tensor([len(t) for t in targets]), zero_infinity=True,
            )
            optimizer.zero_grad(set_to_none=True)
            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
            optimizer.step()
            schedule.step()
            total += float(loss.detach())
        if log:
            print(f"epoch {epoch + 1}/{epochs} loss {total / len(groups):.3f} {time.time() - started:.0f}s", flush=True)
    return model.eval()


@torch.no_grad()
def log_probabilities(model: SequenceRecognizer, clips: Sequence[Clip]) -> list[np.ndarray]:
    out: list[np.ndarray | None] = [None] * len(clips)
    for group in batches(clips, 64):
        x, lengths = pad([clips[i].frames for i in group])
        for i, scores, length in zip(group, model(x, lengths).numpy(), lengths.tolist()):
            out[i] = scores[:length]
    return out  # type: ignore[return-value]


def sentence_ctc_scores(log_probs: np.ndarray, sentences: Sequence[Sequence[int]]) -> np.ndarray:
    """Log-likelihood of each known sentence given the whole turn (CTC forward pass)."""
    targets = [torch.tensor(s) for s in sentences]
    x = torch.from_numpy(log_probs)[:, None].expand(-1, len(targets), -1)
    return -torch.nn.functional.ctc_loss(
        x, torch.cat(targets), torch.full((len(targets),), len(log_probs)),
        torch.tensor([len(t) for t in targets]), reduction="none",
    ).numpy()


def evaluate(model: SequenceRecognizer, clips: Sequence[Clip], vocabulary: Sequence[str], known: Sequence[tuple[str, ...]]):
    index = {gloss: i for i, gloss in enumerate(vocabulary)}
    encoded = [[index[g] for g in sentence] for sentence in known]
    outputs = log_probabilities(model, clips)
    references = [clip.glosses for clip in clips]
    free = [[g for g, _ in greedy_decode(o, vocabulary)] for o in outputs]
    ranked = [np.argsort(-sentence_ctc_scores(o, encoded)) for o in outputs]
    phrases = [i for i, r in enumerate(references) if len(r) > 1]
    top = np.array([known[r[0]] == ref for r, ref in zip(ranked, references)])
    top5 = np.array([ref in [known[k] for k in r[:5]] for r, ref in zip(ranked, references)])
    return {
        "free_decoding": score(references, free),
        "free_decoding_phrases_only": score([references[i] for i in phrases], [free[i] for i in phrases]),
        "known_sentence_top1": float(top.mean()),
        "known_sentence_top1_phrases_only": float(top[phrases].mean()),
        "known_sentence_top5": float(top5.mean()),
    }


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("corpus", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--epochs", type=int, default=30)
    parser.add_argument("--width", type=int, default=160)
    parser.add_argument("--signers", nargs="*", help="Held-out signers to run; default is every signer.")
    parser.add_argument("--threads", type=int, default=4)
    parser.add_argument("--seed", type=int, default=7)
    args = parser.parse_args()
    torch.set_num_threads(args.threads)
    clips = load_corpus(args.corpus)
    args.out.mkdir(parents=True, exist_ok=True)
    for signer in args.signers or sorted({c.signer for c in clips}):
        fit = [c for c in clips if c.signer != signer]
        held = [c for c in clips if c.signer == signer]
        assert_disjoint_signers(train=fit, test=held)
        vocabulary = vocabulary_of(fit)
        known = sorted({c.glosses for c in fit})
        model = train(fit, vocabulary, args.epochs, args.seed, args.width)
        rng = np.random.default_rng(args.seed)
        report = {"held_out_signer": signer, "train_clips": len(fit), "test_clips": len(held),
                  "vocabulary": len(vocabulary) - 1, "known_sentences": len(known), "epochs": args.epochs,
                  **evaluate(model, held, vocabulary, known)}
        streams = join_sentences(held, rng, 300)
        guesses = [[g for g, _ in greedy_decode(o, vocabulary)] for o in log_probabilities(model, streams)]
        report["joined_sentences_free_decoding"] = score([s.glosses for s in streams], guesses)
        (args.out / f"{signer}.json").write_text(json.dumps(report, indent=2) + "\n")
        torch.save({"state": model.state_dict(), "vocabulary": vocabulary, "width": args.width}, args.out / f"{signer}.pt")
        print(json.dumps(report), flush=True)


if __name__ == "__main__":
    main()
