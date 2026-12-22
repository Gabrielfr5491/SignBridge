"""Research-only text translation, not video or animation.
Corpus: Lima et al., VLibrasBD v2, DOI 10.17632/ryj88ckjww.2, CC BY-SA 4.0.
Optional second corpus: Silva et al., DOI 10.17632/v7gyc4fvrc.1, CC BY-SA 4.0.
The tokenizer and every checkpoint are trained exclusively on the training split.
"""

import argparse
import hashlib
import io
import json
import random
import time
from collections import defaultdict
from pathlib import Path

import sentencepiece as sp
import torch
from torch.nn.utils.rnn import pad_sequence

from sentence_beam import decode
from train_continuous_libras import edit_distance
from train_text_gloss import (
    BOS,
    EOS,
    MAX_TOKENS,
    PAD,
    SentenceTranslator,
    load_pairs,
    tokenize,
)


def main():
    p = argparse.ArgumentParser()
    p.add_argument("--reverse", action="store_true")
    p.add_argument("--epochs", type=int, default=5)
    p.add_argument("--csv", type=Path, required=True)
    p.add_argument("--out", type=Path, required=True)
    p.add_argument("--bilingual", type=Path)
    p.add_argument(
        "--warm-start", type=Path, help="Prior model directory from this same split"
    )
    p.add_argument(
        "--refine",
        action="store_true",
        help="Use lower LR, higher dropout and a new 500-sentence test block",
    )
    p.add_argument(
        "--dialogue", action="store_true",
        help="Specialize a reverse checkpoint on short first/second person glosses",
    )
    p.add_argument("--beam", type=int, choices=range(1, 9), default=1)
    a = p.parse_args()
    if a.dialogue and not (a.reverse and a.refine):
        p.error("Dialogue requires --reverse --refine and a general checkpoint")
    if a.refine and not a.warm_start:
        p.error("Refinement requires a prior checkpoint")
    if a.warm_start and a.warm_start.resolve() == a.out.resolve():
        p.error("Use a separate output directory for continued training")
    if a.epochs < 1:
        p.error("Positive epoch count required")
    dataset = "10.17632/ryj88ckjww.2" + (
        " + 10.17632/v7gyc4fvrc.1" if a.bilingual else ""
    )
    torch.manual_seed(42)
    torch.set_num_threads(2)
    torch.set_num_interop_threads(1)
    groups, audit = load_pairs(a.csv, a.reverse, a.bilingual)
    groups = {
        k: [(s, t) for s, t in r if max(len(tokenize(s)), len(tokenize(t))) <= 16]
        for k, r in groups.items()
    }
    # A joint vocabulary avoids unknown words caused by rare inflections.
    # Preserve casing and punctuation in both languages.
    train = groups["train"]
    rng = random.Random(42)
    mp = io.BytesIO()
    sp.SentencePieceTrainer.train(
        sentence_iterator=(v for pair in train for v in pair),
        model_writer=mp,
        vocab_size=4096,
        model_type="bpe",
        character_coverage=1.0,
        pad_id=0,
        bos_id=1,
        eos_id=2,
        unk_id=3,
        num_threads=4,
        hard_vocab_limit=False,
        minloglevel=2,
    )
    tok = sp.SentencePieceProcessor(model_proto=mp.getvalue())

    def enc(s):
        return torch.tensor([BOS, *tok.encode(s), EOS], dtype=torch.long)

    def to_batch(g):
        return pad_sequence(
            [z[0] for z in g], batch_first=True, padding_value=PAD
        ), pad_sequence([z[1] for z in g], batch_first=True, padding_value=PAD)

    for split in ("validation", "test"):
        groups[split] = [
            (s, t)
            for s, t in groups[split]
            if max(len(tok.encode(s)), len(tok.encode(t))) <= MAX_TOKENS
        ]
    if not groups["validation"] or len(groups["test"]) < 1000:
        raise ValueError("Insufficient evaluation data")
    if a.dialogue:
        # Keep the original tokenizer. Exclude all previous test blocks before
        # filtering, so their examples cannot reappear under the new ordering.
        groups["test"] = sorted(
            groups["test"], key=lambda pair: hashlib.sha256(pair[0].encode()).digest()
        )[2000:]
        persons = {"EU", "VOCÊ", "VOCÊS", "NÓS", "TU"}
        groups = {
            split: [(s, t) for s, t in pairs
                    if persons.intersection(s.split()) and t.endswith((".", "?", "!"))]
            for split, pairs in groups.items()
        }
        train = groups["train"]
        audit["dialogue_subset"] = {k: len(v) for k, v in groups.items()}
        if min(map(len, groups.values())) < 250:
            raise ValueError("Insufficient first/second person examples")
    rows = [(enc(s), enc(t)) for s, t in train]
    rows = [(s, t) for s, t in rows if max(len(s), len(t)) <= MAX_TOKENS + 2]
    buckets = defaultdict(list)
    for s, t in rows:
        buckets[(max(len(s), len(t)) + 3) // 4].append((s, t))
    net = SentenceTranslator(len(tok), len(tok))
    # Both sides use the same token units, share their input embedding lookup.
    net.target = net.source
    offset = 0
    prior = None
    if a.warm_start:
        prior = torch.load(
            a.warm_start / "candidate.pt", map_location="cpu", weights_only=True
        )
        old = sp.SentencePieceProcessor(
            model_file=str(a.warm_start / "tokenizer.model")
        )
        direction = "gloss-to-pt" if a.reverse else "pt-to-gloss"
        if prior["dataset"] != dataset or prior["direction"] != direction:
            raise ValueError("Incompatible checkpoint dataset or direction")
        if len(old) != len(tok) or any(
            old.id_to_piece(i) != tok.id_to_piece(i) for i in range(len(tok))
        ):
            raise ValueError("Token mappings changed")
        net.load_state_dict(prior["state_dict"])
        offset = prior["epoch"]
        rng.seed(42 + offset)
        torch.manual_seed(42 + offset)
    if a.refine:
        if not a.dialogue and len(groups["test"]) < 2000:
            raise ValueError("Refinement needs a full additional test block")
        for layer in net.modules():
            if isinstance(layer, torch.nn.Dropout):
                layer.p = 0.18
    learning_rate = 0.00025 if a.refine else (0.0005 if prior else 0.001)
    optim = torch.optim.AdamW(net.parameters(), lr=learning_rate)
    lossfn = torch.nn.CrossEntropyLoss(ignore_index=PAD)
    a.out.mkdir(parents=True, exist_ok=True)
    (a.out / "tokenizer.model").write_bytes(mp.getvalue())
    audit["short_sentence_split_sizes"] = {k: len(v) for k, v in groups.items()}
    audit["train_after_piece_limit"] = len(rows)
    print(json.dumps(audit), flush=True)

    def batches():
        b = []
        for group in buckets.values():
            rng.shuffle(group)
            b.extend(group[i : i + 96] for i in range(0, len(group), 96))
        rng.shuffle(b)
        return b

    @torch.no_grad()
    def score(split, limit):
        net.eval()
        n = errors = words = exact = 0
        # Fixed split sample by hash; not used to train.
        data = sorted(
            groups[split], key=lambda pair: hashlib.sha256(pair[0].encode()).digest()
        )[:limit]
        for j in range(0, len(data), 32):
            chunk = data[j : j + 32]
            s = pad_sequence(
                [enc(x) for x, _ in chunk], batch_first=True, padding_value=PAD
            )
            seq = decode(net, s, a.beam)
            for (_, ref), ids in zip(chunk, seq.tolist()):
                pieces = []
                for idx in ids[1:]:
                    if idx == EOS:
                        break
                    if idx != PAD:
                        pieces.append(idx)
                hyp = tokenize(tok.decode(pieces)) if EOS in ids else []
                reference = tokenize(ref)
                n += 1
                errors += edit_distance(reference, hyp)
                words += len(reference)
                exact += reference == hyp
        return {
            "sentence_count": n,
            "token_error_rate": errors / max(words, 1),
            "exact_sentence_rate": exact / max(n, 1),
        }

    best = 1e9
    if prior:
        val = score("validation", 250)
        best = val["token_error_rate"]
        torch.save(prior, a.out / "candidate.pt")
        (a.out / "validation.json").write_text(
            json.dumps({"audit": audit, "validation": val, "epoch": offset}, indent=2)
        )
        print("prior validation", val, flush=True)
    start = time.time()
    stale = 0
    for epoch in range(offset, offset + a.epochs):
        net.train()
        for i, g in enumerate(batches()):
            s, t = to_batch(g)
            logits = net(s, t[:, :-1])
            loss = lossfn(logits.reshape(-1, len(tok)), t[:, 1:].reshape(-1))
            if not torch.isfinite(loss):
                raise ValueError("Non-finite text training loss")
            optim.zero_grad()
            loss.backward()
            torch.nn.utils.clip_grad_norm_(net.parameters(), 1)
            optim.step()
            if i % 100 == 0:
                print(
                    "epoch",
                    epoch + 1,
                    "batch",
                    i,
                    "loss",
                    round(loss.item(), 3),
                    "seconds",
                    round(time.time() - start, 1),
                    flush=True,
                )
        val = score("validation", 250)
        print("validation", epoch + 1, val, flush=True)
        if val["token_error_rate"] < best:
            stale = 0
            best = val["token_error_rate"]
            torch.save(
                {
                    "state_dict": net.state_dict(),
                    "research_only": True,
                    "epoch": epoch + 1,
                    "source_license": "CC BY-SA 4.0",
                    "dataset": dataset,
                    "direction": "gloss-to-pt" if a.reverse else "pt-to-gloss",
                    "vocab_size": len(tok),
                },
                a.out / "candidate.pt",
            )
            (a.out / "validation.json").write_text(
                json.dumps(
                    {"audit": audit, "validation": val, "epoch": epoch + 1}, indent=2
                )
            )
        elif prior:
            stale += 1
            if stale >= 2:
                break
        if prior:
            for group in optim.param_groups:
                group["lr"] *= 0.8
    state = torch.load(a.out / "candidate.pt", weights_only=True)
    net.load_state_dict(state["state_dict"])
    # final held-out test: use a distinct deterministic half from the word baseline.
    groups["test"] = sorted(
        groups["test"], key=lambda pair: hashlib.sha256(pair[0].encode()).digest()
    )[0 if a.dialogue else 500:]
    test = score("test", 500)
    metrics = {
        "beam": a.beam,
        "start_epoch": offset,
        "initial_lr": learning_rate,
        "refine": a.refine,
        "last_epoch": epoch + 1,
        "direction": state["direction"],
        "audit": audit,
        "test": test,
        "validation": json.loads((a.out / "validation.json").read_text())["validation"],
        "epoch": state["epoch"],
        "production_ready": False,
        "dataset": dataset,
        "source_license": "CC BY-SA 4.0",
    }
    if a.dialogue:
        metrics["focus"] = "first_second_person"
        metrics["excluded_test_prefix"] = 2000
        net.load_state_dict(prior["state_dict"])
        metrics["prior_test"] = score("test", 500)
    elif prior and len(groups["test"]) >= 1000:
        extra_offset = 1000 if a.refine else 500
        metrics["additional_test_start"] = 500 + extra_offset
        groups["test"] = groups["test"][extra_offset:]
        metrics["additional_test"] = score("test", 500)
        net.load_state_dict(prior["state_dict"])
        metrics["prior_additional_test"] = score("test", 500)
    (a.out / "metrics.json").write_text(json.dumps(metrics, indent=2))
    print(json.dumps(metrics), flush=True)


if __name__ == "__main__":
    main()
