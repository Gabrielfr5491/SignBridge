"""Experimental continuous Libras recognition (landmarks -> ordered glosses).

Not a production model. The manifest must contain consented sentence recordings
already converted to the same 186-value layout as phraseFrame in the frontend.
No media or model is uploaded by this script.
"""
from __future__ import annotations

import argparse
import json
from pathlib import Path
import random

import numpy as np
import torch
from torch import nn
from torch.nn.utils.rnn import pack_padded_sequence, pad_packed_sequence, pad_sequence
from torch.utils.data import DataLoader

FEATURES = 186
SPLITS = ("train", "validation", "test")


def read_manifest(path: Path):
    """Reject overlapping signers, duplicated recordings, unknown provenance."""
    rows = json.loads(path.read_text(encoding="utf-8"))
    root = path.parent.resolve()
    people = {}
    conversations = {}
    turns = set()
    has_dialogue = any("conversation_id" in row or "turn_index" in row for row in rows)
    ids = set()
    files = set()
    groups = {split: [] for split in SPLITS}
    for row in rows:
        split = row["split"]
        person = row["signer"]
        recording = row["recording_id"]
        if split not in groups or not person or not recording:
            raise ValueError("Missing signer, recording ID or split")
        if person in people and people[person] != split:
            raise ValueError("Signer leakage between splits")
        people[person] = split
        if has_dialogue:
            conversation = row.get("conversation_id")
            turn = row.get("turn_index")
            if not isinstance(conversation, str) or not conversation.strip():
                raise ValueError("Missing conversation ID")
            if type(turn) is not int or turn < 0:
                raise ValueError("Expected a nonnegative turn index")
            if conversations.setdefault(conversation, split) != split:
                raise ValueError("Conversation leakage between splits")
            if (conversation, turn) in turns:
                raise ValueError("Duplicate conversation turn")
            turns.add((conversation, turn))
        if recording in ids:
            raise ValueError("Duplicate recording ID")
        ids.add(recording)
        if not row.get("license") or row.get("consent_verified") is not True:
            raise ValueError("License and consent must be verified before training")
        file = (root / row["landmarks"]).resolve()
        if not file.is_relative_to(root) or file in files:
            raise ValueError("Invalid or duplicate landmark path")
        files.add(file)
        tokens = row["glosses"]
        if not isinstance(tokens, list) or any(not isinstance(t, str) or not t.strip() for t in tokens):
            raise ValueError("Glosses must be an ordered list, or [] for idle controls")
        features = np.load(file, allow_pickle=False)
        if features.ndim != 2 or not 8 <= len(features) <= 1800 or features.shape[1] != FEATURES:
            raise ValueError("Expected (8..1800, 186) landmarks")
        if not np.isfinite(features).all():
            raise ValueError("Non-finite landmark coordinates")
        if len(tokens) + sum(a == b for a, b in zip(tokens, tokens[1:])) > len(features):
            raise ValueError("Not enough timesteps for CTC target")
        groups[split].append((torch.tensor(features, dtype=torch.float32), tokens))
    if any(not group for group in groups.values()):
        raise ValueError("Train/validation/test and distinct signers are required")
    if any(not any(tokens for _, tokens in group) for group in groups.values()):
        raise ValueError("Each split needs at least one signed sentence")
    if any(not any(not tokens for _, tokens in group) for group in groups.values()):
        raise ValueError("Each split needs idle/out-of-vocabulary negative examples with no gloss target")
    return groups


def collate(rows):
    frames, targets = zip(*rows)
    lengths = torch.tensor([len(x) for x in frames], dtype=torch.long)
    return pad_sequence(frames, batch_first=True), lengths, targets


class ContinuousCTC(nn.Module):
    """Variable-length temporal encoder; excludes padding from both GRU directions."""
    def __init__(self, classes: int):
        super().__init__()
        self.project = nn.Sequential(nn.Linear(FEATURES, 128), nn.LayerNorm(128), nn.GELU())
        self.encoder = nn.GRU(128, 96, batch_first=True, bidirectional=True)
        self.head = nn.Linear(192, classes)

    def forward(self, frames, lengths):
        projected = self.project(frames)
        packed = pack_padded_sequence(projected, lengths.cpu(), batch_first=True, enforce_sorted=False)
        encoded, _ = self.encoder(packed)
        padded, _ = pad_packed_sequence(encoded, batch_first=True, total_length=frames.shape[1])
        return self.head(padded).log_softmax(dim=-1)


def decode(ids, vocabulary):
    result = []
    previous = 0
    for idx in ids:
        if idx and idx != previous:
            result.append(vocabulary[idx])
        previous = idx
    return result


def edit_distance(expected, proposed):
    row = list(range(len(proposed) + 1))
    for i, x in enumerate(expected, 1):
        next_row = [i]
        for j, y in enumerate(proposed, 1):
            next_row.append(min(row[j] + 1, next_row[-1] + 1, row[j - 1] + (x != y)))
        row = next_row
    return row[-1]


@torch.no_grad()
def evaluate(model, rows, vocabulary):
    model.eval()
    mistakes = words = exact = idle = false_idle = 0
    unknown = 0
    for inputs, lengths, targets in DataLoader(rows, batch_size=16, collate_fn=collate):
        predicted = model(inputs, lengths).argmax(-1)
        for ids, length, target in zip(predicted, lengths, targets):
            guess = decode(ids[:int(length)].tolist(), vocabulary)
            if not target:
                idle += 1
                false_idle += bool(guess)
                continue
            unknown += sum(t not in vocabulary for t in target)
            mistakes += edit_distance(target, guess)
            words += len(target)
            exact += target == guess
    return {
        "gloss_error_rate": mistakes / max(words, 1),
        "exact_sentence_rate": exact / max(len(rows) - idle, 1),
        "idle_false_positive_rate": false_idle / max(idle, 1),
        "sentences": len(rows) - idle,
        "idle_controls": idle,
        "unknown_reference_tokens": unknown,
    }


def train(groups, epochs=20, seed=42):
    torch.manual_seed(seed)
    random.seed(seed)
    vocabulary = ["<blank>"] + sorted({t for _, tokens in groups["train"] for t in tokens})
    if "<blank>" in vocabulary[1:]:
        raise ValueError("Reserved gloss token")
    ids = {token: i for i, token in enumerate(vocabulary)}
    model = ContinuousCTC(len(vocabulary))
    opt = torch.optim.AdamW(model.parameters(), lr=0.001)
    loss_fn = nn.CTCLoss(blank=0, zero_infinity=False)
    best_key = (float("inf"), float("inf"))
    best = None
    for _ in range(epochs):
        model.train()
        for frames, lengths, labels in DataLoader(groups["train"], batch_size=8, shuffle=True, collate_fn=collate):
            token_ids = torch.tensor([ids[t] for label in labels for t in label], dtype=torch.long)
            token_lengths = torch.tensor([len(label) for label in labels], dtype=torch.long)
            loss = loss_fn(model(frames, lengths).transpose(0, 1), token_ids, lengths, token_lengths)
            if not torch.isfinite(loss):
                raise ValueError("Non-finite training loss")
            opt.zero_grad()
            loss.backward()
            nn.utils.clip_grad_norm_(model.parameters(), 2.0)
            opt.step()
        val = evaluate(model, groups["validation"], vocabulary)
        key = (val["gloss_error_rate"] + val["idle_false_positive_rate"], -val["exact_sentence_rate"])
        if key < best_key:
            best_key = key
            best = {k: v.detach().clone() for k, v in model.state_dict().items()}
    if best is None:
        raise ValueError("At least one epoch is required")
    model.load_state_dict(best)
    return model, vocabulary, {
        "validation": evaluate(model, groups["validation"], vocabulary),
        "test": evaluate(model, groups["test"], vocabulary),
        "production_ready": False,
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("manifest", type=Path)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--epochs", type=int, default=20)
    args = parser.parse_args()
    if args.epochs < 1:
        parser.error("--epochs must be positive")
    groups = read_manifest(args.manifest)
    model, vocabulary, metrics = train(groups, args.epochs)
    args.out.mkdir(parents=True, exist_ok=True)
    torch.save({"state_dict": model.state_dict(), "glosses": vocabulary, "features": FEATURES,
                "research_only": True}, args.out / "continuous-candidate.pt")
    (args.out / "metrics.json").write_text(json.dumps(metrics, indent=2))
    print(json.dumps(metrics, indent=2))


if __name__ == "__main__":
    main()
