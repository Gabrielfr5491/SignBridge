"""Research-only copy-augmented sentence translator, trained on VLibrasBD v2.
All tokenizers and weights use only the source-disjoint training split.
This model operates on text/gloss, not video, and is never production-ready.
"""
import argparse
import hashlib
import io
import json
import math
import random
import time
from collections import defaultdict
from pathlib import Path

import sentencepiece as sp
import torch
from torch import nn
from torch.nn.utils.rnn import pad_sequence

from train_text_gloss import BOS, EOS, PAD, MAX_TOKENS, SentenceTranslator, edit_distance, load_pairs, tokenize


class CopyTranslator(SentenceTranslator):
    """Generate a token or copy one from the observed source sequence."""
    def __init__(self, vocabulary_size):
        super().__init__(vocabulary_size, vocabulary_size)
        self.target = self.source
        self.gate = nn.Linear(96, 1)
        self.query = nn.Linear(96, 96, bias=False)
        self.key = nn.Linear(96, 96, bias=False)

    def encode(self, source):
        padding = source.eq(PAD)
        pos = self.position(torch.arange(source.shape[1], device=source.device))
        memory = self.transformer.encoder(self.source(source) + pos, src_key_padding_mask=padding)
        return memory, padding

    def decode(self, source, target, memory, padding):
        pos = self.position(torch.arange(target.shape[1], device=target.device))
        mask = torch.ones((target.shape[1], target.shape[1]), dtype=torch.bool, device=target.device).triu(1)
        hidden = self.transformer.decoder(
            self.target(target) + pos, memory, tgt_mask=mask,
            tgt_key_padding_mask=target.eq(PAD), memory_key_padding_mask=padding,
        )
        weights = torch.bmm(self.query(hidden), self.key(memory).transpose(1, 2)) / math.sqrt(hidden.shape[-1])
        # Copy only content tokens, not padding or boundary tokens. Empty
        # sentences are filtered before training/inference.
        copy_mask = padding | source.eq(BOS) | source.eq(EOS)
        weights = weights.masked_fill(copy_mask[:, None, :], float("-inf")).softmax(-1)
        generated = self.output(hidden).softmax(-1)
        copy = torch.zeros_like(generated)
        copy.scatter_add_(2, source[:, None, :].expand(-1, target.shape[1], -1), weights)
        gate = self.gate(hidden).sigmoid()
        return ((1 - gate) * generated + gate * copy).clamp_min(1e-9).log()

    def forward(self, source, target):
        memory, padding = self.encode(source)
        return self.decode(source, target, memory, padding)


def normalize(text):
    return text.casefold()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--csv", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--reverse", action="store_true")
    parser.add_argument("--epochs", type=int, default=4)
    parser.add_argument("--threads", type=int, default=4)
    args = parser.parse_args()
    if args.epochs < 1 or args.threads < 1:
        parser.error("epochs and threads must be positive")
    torch.set_num_threads(args.threads)
    torch.set_num_interop_threads(1)
    torch.manual_seed(42)
    model_dir = args.out
    model_dir.mkdir(parents=True, exist_ok=True)
    groups, audit = load_pairs(args.csv, args.reverse)
    groups = {k: [(s, t) for s, t in rows if max(len(tokenize(s)), len(tokenize(t))) <= 16]
              for k, rows in groups.items()}
    train = groups["train"]
    randomizer = random.Random(42)
    model_bytes = io.BytesIO()
    sp.SentencePieceTrainer.train(
        sentence_iterator=(normalize(text) for pair in train for text in pair),
        model_writer=model_bytes, vocab_size=4096, model_type="bpe",
        character_coverage=1.0, pad_id=0, bos_id=1, eos_id=2, unk_id=3,
        num_threads=args.threads, hard_vocab_limit=False, minloglevel=2,
    )
    tokenizer = sp.SentencePieceProcessor(model_proto=model_bytes.getvalue())
    def encode(text):
        return torch.tensor([BOS, *tokenizer.encode(normalize(text)), EOS], dtype=torch.long)
    rows = [(encode(s), encode(t)) for s, t in train]
    rows = [(s, t) for s, t in rows if 3 <= min(len(s), len(t)) and max(len(s), len(t)) <= MAX_TOKENS + 2]
    buckets = defaultdict(list)
    for source, target in rows:
        buckets[(max(len(source), len(target)) + 3) // 4].append((source, target))
    def batches():
        result = []
        for bucket in buckets.values():
            randomizer.shuffle(bucket)
            result.extend(bucket[i:i + 96] for i in range(0, len(bucket), 96))
        randomizer.shuffle(result)
        return result
    def batch(rows):
        return (pad_sequence([s for s, _ in rows], batch_first=True, padding_value=PAD),
                pad_sequence([t for _, t in rows], batch_first=True, padding_value=PAD))
    model = CopyTranslator(len(tokenizer))
    optimizer = torch.optim.AdamW(model.parameters(), lr=.001)
    loss_fn = nn.NLLLoss(ignore_index=PAD)
    (model_dir / "tokenizer.model").write_bytes(model_bytes.getvalue())
    audit["short_sentence_split_sizes"] = {k: len(v) for k, v in groups.items()}
    audit["train_after_piece_limit"] = len(rows)

    @torch.no_grad()
    def evaluate(split, count=250, offset=0):
        model.eval()
        data = sorted(groups[split], key=lambda pair: hashlib.sha256(pair[0].encode()).digest())[offset:offset + count]
        exact = errors = tokens = invalid = n = 0
        for start in range(0, len(data), 32):
            chunk = data[start:start + 32]
            source = pad_sequence([encode(s)[:MAX_TOKENS + 2] for s, _ in chunk], batch_first=True, padding_value=PAD)
            memory, padding = model.encode(source)
            seq = torch.full((len(chunk), 1), BOS, dtype=torch.long)
            ended = torch.zeros(len(chunk), dtype=torch.bool)
            for _ in range(MAX_TOKENS + 1):
                logprobs = model.decode(source, seq, memory, padding)[:, -1]
                logprobs[:, PAD] = logprobs[:, BOS] = float("-inf")
                next_id = logprobs.argmax(-1)
                next_id[ended] = PAD
                seq = torch.cat([seq, next_id[:, None]], 1)
                ended |= next_id.eq(EOS)
                if ended.all():
                    break
            for (_, ref), ids in zip(chunk, seq.tolist()):
                out = []
                for index in ids[1:]:
                    if index == EOS:
                        break
                    if index != PAD:
                        out.append(index)
                invalid += int(EOS not in ids or tokenizer.unk_id() in out)
                hyp = tokenize(tokenizer.decode(out))
                reference = tokenize(normalize(ref))
                errors += edit_distance(reference, hyp)
                tokens += len(reference)
                exact += hyp == reference
                n += 1
        return {"sentence_count": n, "token_error_casefold": errors / max(tokens, 1),
                "exact_casefold": exact / max(n, 1), "invalid_candidates": invalid}

    print(json.dumps(audit), flush=True)
    best = float("inf")
    start = time.time()
    for epoch in range(args.epochs):
        model.train()
        for index, examples in enumerate(batches()):
            source, target = batch(examples)
            logits = model(source, target[:, :-1])
            loss = loss_fn(logits.reshape(-1, len(tokenizer)), target[:, 1:].reshape(-1))
            optimizer.zero_grad()
            loss.backward()
            torch.nn.utils.clip_grad_norm_(model.parameters(), 1)
            optimizer.step()
            if index % 100 == 0:
                print("epoch", epoch + 1, "batch", index, "loss", round(loss.item(), 3),
                      "seconds", round(time.time() - start, 1), flush=True)
        val = evaluate("validation")
        print("validation", epoch + 1, val, flush=True)
        if val["token_error_casefold"] < best:
            best = val["token_error_casefold"]
            torch.save({"state_dict": model.state_dict(), "epoch": epoch + 1, "research_only": True,
                        "region": "LIBRAS-BR", "direction": "gloss-to-pt" if args.reverse else "pt-to-gloss",
                        "dataset": "10.17632/ryj88ckjww.2", "source_license": "CC BY-SA 4.0",
                        "architecture": "copy-augmented-transformer", "casefold": True,
                        "vocab_size": len(tokenizer)}, model_dir / "candidate.pt")
            (model_dir / "validation.json").write_text(json.dumps({"audit": audit, "validation": val, "epoch": epoch + 1}, indent=2))
    state = torch.load(model_dir / "candidate.pt", weights_only=True)
    model.load_state_dict(state["state_dict"])
    # Two previous test blocks, 0–499 and 500–999, are not reused.
    test = evaluate("test", count=500, offset=1000)
    metrics = {"audit": audit, "test": test, "validation": json.loads((model_dir / "validation.json").read_text())["validation"],
               "epoch": state["epoch"], "production_ready": False,
               "dataset": "10.17632/ryj88ckjww.2", "source_license": "CC BY-SA 4.0",
               "evaluation": "case-insensitive tokens; fresh test block 1000:1500"}
    (model_dir / "metrics.json").write_text(json.dumps(metrics, indent=2))
    print(json.dumps(metrics), flush=True)


if __name__ == "__main__":
    main()
