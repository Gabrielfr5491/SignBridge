"""Experimental sentence-level Portuguese <-> Libras gloss model.

Use the original pt-br2libras-gloss v2 CSV (CC BY-SA 4.0, DOI
10.17632/ryj88ckjww.2). This trains text/gloss, not camera or animation.
No model or corpus is published by this script.
"""
from __future__ import annotations

import argparse
import csv
import hashlib
import json
import re
import unicodedata
from collections import Counter, defaultdict
from pathlib import Path

import torch
from torch import nn
from torch.nn.utils.rnn import pad_sequence
from torch.utils.data import DataLoader

from train_continuous_libras import edit_distance

PAD, BOS, EOS, UNK = 0, 1, 2, 3
SPECIAL = ["<pad>", "<bos>", "<eos>", "<unk>"]
MAX_TOKENS = 64


def normalized(value):
    return " ".join(unicodedata.normalize("NFC", value).split())


def tokenize(value):
    # Preserve punctuation, accent and annotation symbols instead of deleting
    # interrogative/negative terms. This is a provisional word-level notation.
    return re.findall(r"\w+|[^\w\s]", normalized(value), re.UNICODE)


def partition(source):
    digest = hashlib.sha256(normalized(source).casefold().encode()).digest()
    bucket = int.from_bytes(digest[:4], "big") % 100
    return "train" if bucket < 80 else "validation" if bucket < 90 else "test"


def read_pairs(path, columns):
    with Path(path).open(encoding="utf-8-sig", newline="") as file:
        reader = csv.DictReader(file)
        if not set(columns).issubset(reader.fieldnames or []):
            raise ValueError(f"Expected CSV columns {columns}")
        for row in reader:
            yield tuple(normalized(row[key] or "") for key in columns)


def load_pairs(path, reverse=False, bilingual=None):
    groups = defaultdict(set)
    ignored = 0
    sources = [(path, ("pt-br", "libras-gloss"))]
    if bilingual is not None:
        sources.append((bilingual, ("portuguese", "libras")))
    seen = set()
    added = 0
    for index, (file, columns) in enumerate(sources):
        for source, target in read_pairs(file, columns):
            if bilingual is not None:
                key = (source.casefold(), target.casefold())
                if key in seen:
                    continue
                seen.add(key)
                added += index
            if reverse:
                source, target = target, source
            if not source or not target or max(len(tokenize(source)), len(tokenize(target))) > MAX_TOKENS:
                ignored += 1
                continue
            groups[source.casefold()].add((source, target))
    splits = {"train": [], "validation": [], "test": []}
    ambiguous = 0
    for key, candidates in sorted(groups.items()):
        if len({target for _, target in candidates}) != 1:
            ambiguous += 1
            continue
        source, target = min(candidates)
        splits[partition(key)].append((source, target))
    if any(not values for values in splits.values()):
        raise ValueError("Each split requires sentence pairs")
    return splits, {"additional_unique_pairs": added, "empty_or_long_rows": ignored, "ambiguous_source_groups": ambiguous,
                    "split_sizes": {k: len(v) for k, v in splits.items()}}


def make_vocab(texts, min_frequency=2):
    counts = Counter(token for line in texts for token in tokenize(line))
    return SPECIAL + sorted(token for token, count in counts.items()
                            if count >= min_frequency and token not in SPECIAL)


def encode(text, vocabulary):
    return torch.tensor([BOS, *(vocabulary.get(t, UNK) for t in tokenize(text)), EOS])


class SentenceTranslator(nn.Module):
    def __init__(self, sources, targets):
        super().__init__()
        dim = 96
        self.source = nn.Embedding(sources, dim, padding_idx=PAD)
        self.target = nn.Embedding(targets, dim, padding_idx=PAD)
        self.position = nn.Embedding(MAX_TOKENS + 3, dim)
        self.transformer = nn.Transformer(d_model=dim, nhead=4, num_encoder_layers=2,
                                          num_decoder_layers=2, dim_feedforward=192,
                                          batch_first=True, dropout=0.1)
        self.output = nn.Linear(dim, targets)

    def forward(self, source, target):
        pos_source = self.position(torch.arange(source.shape[1], device=source.device))
        pos_target = self.position(torch.arange(target.shape[1], device=target.device))
        mask = torch.ones((target.shape[1], target.shape[1]), device=target.device, dtype=torch.bool).triu(1)
        hidden = self.transformer(
            self.source(source) + pos_source, self.target(target) + pos_target,
            tgt_mask=mask, src_key_padding_mask=source.eq(PAD),
            tgt_key_padding_mask=target.eq(PAD), memory_key_padding_mask=source.eq(PAD),
        )
        return self.output(hidden)


def batch(rows, source_ids, target_ids):
    return (pad_sequence([encode(s, source_ids) for s, _ in rows], batch_first=True, padding_value=PAD),
            pad_sequence([encode(t, target_ids) for _, t in rows], batch_first=True, padding_value=PAD))


@torch.no_grad()
def predict(model, sources, target_vocab):
    model.eval()
    target = torch.full((sources.size(0), 1), BOS, dtype=torch.long)
    finished = torch.zeros(sources.size(0), dtype=torch.bool)
    for _ in range(MAX_TOKENS + 1):
        logits = model(sources, target)[:, -1]
        logits[:, PAD] = logits[:, BOS] = float("-inf")
        next_id = logits.argmax(-1)
        next_id[finished] = PAD
        target = torch.cat([target, next_id[:, None]], dim=1)
        finished |= next_id.eq(EOS)
        if finished.all():
            break
    results = []
    for row in target.tolist():
        values = []
        for id_ in row[1:]:
            if id_ == EOS:
                break
            if id_ != PAD:
                values.append(target_vocab[id_])
        results.append(values)
    return results


def evaluate(model, rows, source_ids, target_ids, target_vocab, limit):
    mistakes = length = exact = 0
    # Select a fixed, deterministic subset within each split; no training pairs.
    rows = sorted(rows, key=lambda pair: hashlib.sha256(pair[0].encode()).digest())[:limit]
    for group in DataLoader(rows, batch_size=32, collate_fn=lambda items: items):
        source, _ = batch(group, source_ids, target_ids)
        for (_, text), guess in zip(group, predict(model, source, target_vocab)):
            reference = tokenize(text)
            mistakes += edit_distance(reference, guess)
            length += len(reference)
            exact += reference == guess
    return {"sentence_count": len(rows), "token_error_rate": mistakes / max(length, 1),
            "exact_sentence_rate": exact / max(len(rows), 1)}


def train(splits, epochs=5, eval_limit=500, min_frequency=2):
    torch.manual_seed(42)
    source_vocab = make_vocab((s for s, _ in splits["train"]), min_frequency)
    target_vocab = make_vocab((t for _, t in splits["train"]), min_frequency)
    source_ids, target_ids = [{token: i for i, token in enumerate(v)} for v in (source_vocab, target_vocab)]
    model = SentenceTranslator(len(source_vocab), len(target_vocab))
    optimizer = torch.optim.AdamW(model.parameters(), lr=0.001)
    loss_fn = nn.CrossEntropyLoss(ignore_index=PAD)
    best = None
    best_error = float("inf")
    for _ in range(epochs):
        model.train()
        for source, target in DataLoader(splits["train"], batch_size=32, shuffle=True,
                                          collate_fn=lambda rows: batch(rows, source_ids, target_ids)):
            logits = model(source, target[:, :-1])
            loss = loss_fn(logits.reshape(-1, len(target_vocab)), target[:, 1:].reshape(-1))
            optimizer.zero_grad()
            loss.backward()
            nn.utils.clip_grad_norm_(model.parameters(), 1.0)
            optimizer.step()
        validation = evaluate(model, splits["validation"], source_ids, target_ids, target_vocab, eval_limit)
        if validation["token_error_rate"] < best_error:
            best_error = validation["token_error_rate"]
            best = {k: v.detach().clone() for k, v in model.state_dict().items()}
    if best is None:
        raise ValueError("At least one epoch is required")
    model.load_state_dict(best)
    metrics = {split: evaluate(model, splits[split], source_ids, target_ids, target_vocab, eval_limit)
               for split in ("validation", "test")}
    return model, source_vocab, target_vocab, metrics


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--epochs", type=int, default=5)
    parser.add_argument("--eval-limit", type=int, default=500)
    parser.add_argument("--reverse", action="store_true")
    args = parser.parse_args()
    if args.epochs < 1 or args.eval_limit < 1:
        parser.error("Epochs and evaluation limit must be positive")
    splits, audit = load_pairs(args.csv, args.reverse)
    model, source, target, metrics = train(splits, args.epochs, args.eval_limit)
    metrics.update(audit=audit, production_ready=False,
                   direction="gloss-to-pt" if args.reverse else "pt-to-gloss",
                   dataset="10.17632/ryj88ckjww.2", license="CC BY-SA 4.0")
    args.out.mkdir(parents=True, exist_ok=True)
    torch.save({"state_dict": model.state_dict(), "source_vocab": source, "target_vocab": target,
                "research_only": True, "direction": metrics["direction"],
                "source_license": metrics["license"], "dataset": metrics["dataset"]},
               args.out / "text-gloss-candidate.pt")
    (args.out / "metrics.json").write_text(json.dumps(metrics, indent=2))
    print(json.dumps(metrics, indent=2))


if __name__ == "__main__":
    main()
