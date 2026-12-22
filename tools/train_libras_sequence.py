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

from libras_decoder import (FOREIGN_SIGN, MIN_CONFIDENCE, WEAKEST_SIGN, DecodedSentence, SentenceDecoder,
                            StreamingTranslator)
from libras_sequence import (
    BLANK_TOKEN, FPS, Clip, SequenceRecognizer, assert_disjoint_signers, augment, compose, greedy_decode, join,
    mirror, score, transition, with_rest,
)
from libras_vocabulary import label_glosses


def load_corpus(path: Path) -> list[Clip]:
    """Clips of a corpus. Left-handed people are mirrored: the reader does the same before the network sees them."""
    with np.load(path, allow_pickle=False) as data:
        frames, ends = data["frames"], data["ends"]
        sentences, signers = data["sentences"].tolist(), data["signers"].tolist()
        hands = data["hands"].tolist() if "hands" in data else ["right"] * len(ends)
    starts = np.r_[0, ends[:-1]]
    return [
        Clip(mirror(frames[a:b]) if hand == "left" else frames[a:b], label_glosses(sentence), signer)
        for a, b, sentence, signer, hand in zip(starts, ends, sentences, signers, hands, strict=True)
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


def join_sentences(clips: Sequence[Clip], rng: np.random.Generator, count: int, mixed_share: float = 0.25) -> list[Clip]:
    """Streams of 2-4 real recordings, half of the joints with the hands lowered in between.

    Most streams come from one person. ``mixed_share`` of them join people, so signs that only some people
    recorded are also seen next to everyone else's sentences.
    """
    by_signer: dict[str, list[Clip]] = {}
    for clip in clips:
        by_signer.setdefault(clip.signer, []).append(clip)
    signers = sorted(by_signer)
    joined = []
    for i in range(count):
        size = int(rng.integers(2, 5))
        if rng.random() < mixed_share:
            people = rng.choice(len(signers), min(size, len(signers)), replace=False)
            picks = [by_signer[signers[p]][int(rng.integers(len(by_signer[signers[p]])))] for p in people]
        else:
            # A random recording picks the person, so people count by how much they recorded.
            pool = by_signer[clips[int(rng.integers(len(clips)))].signer]
            picks = [pool[p] for p in rng.choice(len(pool), min(size, len(pool)), replace=False)]
        joined.append(compose(picks, rng, pause_share=0.5, same_signer=False))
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
    batch_size: int = 32, rate: float = 2e-3, joined_share: float = 0.4, rest_share: float = 0.03, log: bool = True,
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
            with torch.autocast("cpu", torch.bfloat16):  # twice as fast on recent processors, same loss
                outputs = model(x, lengths)
            loss = torch.nn.functional.ctc_loss(
                outputs.transpose(0, 1), torch.cat(targets), lengths,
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
        "free_decoding_phrases_only": (
            score([references[i] for i in phrases], [free[i] for i in phrases]) if phrases else None
        ),
        "known_sentence_top1": float(top.mean()),
        "known_sentence_top1_phrases_only": float(top[phrases].mean()) if phrases else None,
        "known_sentence_top5": float(top5.mean()),
    }


def conversations(clips: Sequence[Clip], rng: np.random.Generator,
                  count: int) -> list[tuple[np.ndarray, list[tuple[str, ...]], list[int]]]:
    """Streams of 2-4 recordings of one person who then rests, with their sentences and where each one ends."""
    result = []
    for _ in range(count):
        picks = [clips[i] for i in rng.choice(len(clips), int(rng.integers(2, 5)), replace=False)]
        frames, ends = join(picks, rng, pause_share=0.5)
        rest = picks[0].frames[:1]
        stream = np.concatenate([frames, transition(frames[-1], rest[0], 5), np.repeat(rest, 5 * FPS, 0)])
        result.append((stream, [clip.glosses for clip in picks], ends))
    return result


@torch.no_grad()
def evaluate_live(model: SequenceRecognizer, held: Sequence[Clip], vocabulary: Sequence[str],
                  known: Sequence[tuple[str, ...]], rng: np.random.Generator, count: int = 150) -> dict:
    """What the person at the camera gets: frames go in one by one and sentences come out."""
    index = {gloss: i for i, gloss in enumerate(vocabulary)}
    decoder = SentenceDecoder([[index[g] for g in sentence] for sentence in known],
                              weakest_sign=WEAKEST_SIGN, foreign_sign=FOREIGN_SIGN)

    def network(frames: np.ndarray) -> np.ndarray:
        return model(torch.from_numpy(frames)[None])[0].numpy()

    def read(frames: np.ndarray) -> tuple[list[DecodedSentence], list[int]]:
        """The sentences and how many frames had gone in when each one came out."""
        reader, found, moments = StreamingTranslator(network, decoder), [], []
        for count, frame in enumerate(frames, 1):
            ready = reader.push(frame)
            found += ready
            moments += [count] * len(ready)
        rest = reader.finish()
        return found + rest, moments + [len(frames)] * len(rest)

    references, hypotheses, delays, judged = [], [], [], []
    for stream, sentences, ends in conversations(held, rng, count):
        found, moments = read(stream)
        references.append(sentences)
        hypotheses.append([known[f.sentence] for f in found])
        judged += [(round(f.confidence, 4), known[f.sentence] in sentences) for f in found]
        following = 0
        for sentence, moment in zip(hypotheses[-1], moments):
            if sentence in sentences[following:]:
                position = sentences.index(sentence, following)
                delays.append((moment - ends[position]) / FPS)
                following = position + 1
    still = [read(np.repeat(clip.frames[:1], 20 * FPS, 0))[0] for clip in rest_clips(held, rng, 40)]
    result = score(references, hypotheses)
    return {
        "conversations": result["sentences"], "sentences": result["glosses"],
        "sentence_error_rate": result["gloss_error_rate"], "fully_correct_conversations": result["exact_sentence_rate"],
        "delay_seconds_median": float(np.median(delays)) if delays else None,
        "delay_seconds_p90": float(np.percentile(delays, 90)) if delays else None,
        "false_sentences_per_minute_at_rest": sum(map(len, still)) / (len(still) * 20 / 60),
        "confidence_and_correct": judged,
    }


@torch.no_grad()
def evaluate_outside(model: SequenceRecognizer, clips: Sequence[Clip], vocabulary: Sequence[str],
                     known: Sequence[tuple[str, ...]], minimum: float = MIN_CONFIDENCE, checked: bool = True) -> dict[str, int]:
    """What the site would show for sentences that are not on its list."""
    index = {gloss: i for i, gloss in enumerate(vocabulary)}
    limits = {"weakest_sign": WEAKEST_SIGN, "foreign_sign": FOREIGN_SIGN} if checked else {}
    decoder = SentenceDecoder([[index[g] for g in sentence] for sentence in known], **limits)
    counts = {"nothing": 0, "only_true_parts": 0, "something_wrong": 0}
    for clip in clips:
        reader = StreamingTranslator(lambda frames: model(torch.from_numpy(frames)[None])[0].numpy(), decoder)
        found = [f for frame in clip.frames for f in reader.push(frame)] + reader.finish()
        shown = [known[f.sentence] for f in found if f.confidence >= minimum]

        def contained(sentence: tuple[str, ...]) -> bool:
            signed = iter(clip.glosses)
            return all(gloss in signed for gloss in sentence)

        kind = "nothing" if not shown else "only_true_parts" if all(map(contained, shown)) else "something_wrong"
        counts[kind] += 1
    return counts


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("corpus", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--epochs", type=int, default=30)
    parser.add_argument("--width", type=int, default=160)
    parser.add_argument("--extra", nargs="*", type=Path, default=[], help="More corpora in the same format.")
    parser.add_argument("--signers", nargs="*",
                        help='Held-out signers to run; default is every signer. "A+B" leaves both out of one model.')
    parser.add_argument("--unseen-sentences", type=float, default=0.0,
                        help="Also keep this share of the multi-sign sentences out of training, to test new combinations.")
    parser.add_argument("--final", action="store_true", help="Train on every signer, for export. Reports no accuracy.")
    parser.add_argument("--threads", type=int, default=4)
    parser.add_argument("--seed", type=int, default=7)
    args = parser.parse_args()
    torch.set_num_threads(args.threads)
    clips = [clip for path in (args.corpus, *args.extra) for clip in load_corpus(path)]
    args.out.mkdir(parents=True, exist_ok=True)

    def save(model: SequenceRecognizer, vocabulary: list[str], known: list[tuple[str, ...]], name: str) -> None:
        torch.save({"state": model.state_dict(), "vocabulary": vocabulary, "width": args.width,
                    "sentences": [list(k) for k in known]}, args.out / f"{name}.pt")

    if args.final:
        vocabulary = vocabulary_of(clips)
        save(train(clips, vocabulary, args.epochs, args.seed, args.width), vocabulary,
             sorted({c.glosses for c in clips}), "final")
        return
    for group in args.signers or sorted({c.signer for c in clips}):
        signers = group.split("+")
        fit = [c for c in clips if c.signer not in signers]
        held = [c for c in clips if c.signer in signers]
        rng = np.random.default_rng(args.seed)
        new: set[tuple[str, ...]] = set()
        if args.unseen_sentences:
            phrases = sorted({c.glosses for c in fit if len(c.glosses) > 2})
            new = {phrases[i] for i in rng.choice(len(phrases), int(len(phrases) * args.unseen_sentences), replace=False)}
            fit = [c for c in fit if c.glosses not in new]
        assert_disjoint_signers(train=fit, test=held)
        vocabulary = vocabulary_of(fit)
        known = sorted({c.glosses for c in fit})
        model = train(fit, vocabulary, args.epochs, args.seed, args.width)
        save(model, vocabulary, known, group + (" unseen" if new else ""))
        for signer in signers:
            own = [c for c in held if c.signer == signer]
            trained_on = [c for c in own if c.glosses in set(known)]
            report = {"held_out_signer": signer, "train_clips": len(fit), "test_clips": len(trained_on),
                      "vocabulary": len(vocabulary) - 1, "known_sentences": len(known), "epochs": args.epochs,
                      **evaluate(model, trained_on, vocabulary, known)}
            report["live"] = evaluate_live(model, trained_on, vocabulary, known, rng)
            name = signer
            unseen = [c for c in own if c.glosses in new]
            if unseen:
                name += " unseen"
                guesses = [[g for g, _ in greedy_decode(o, vocabulary)] for o in log_probabilities(model, unseen)]
                report["unseen_sentences"] = {"different": len(new), **score([c.glosses for c in unseen], guesses),
                                              "shown": evaluate_outside(model, unseen, vocabulary, known)}
            (args.out / f"{name}.json").write_text(json.dumps(report, indent=2) + "\n")
            shown = {k: v for k, v in report["live"].items() if k != "confidence_and_correct"}
            print(json.dumps({**report, "live": shown}), flush=True)


if __name__ == "__main__":
    main()
