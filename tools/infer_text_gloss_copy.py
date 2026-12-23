"""Inspect a private copy-augmented research checkpoint. Not for atendimento."""
import argparse
import json
from pathlib import Path

import sentencepiece as sp
import torch
from train_text_gloss import BOS, EOS, PAD, MAX_TOKENS
from train_text_gloss_copy import CopyTranslator, normalize


def run(folder: Path, text: str):
    tokenizer = sp.SentencePieceProcessor(model_file=str(folder / "tokenizer.model"))
    state = torch.load(folder / "candidate.pt", weights_only=True, map_location="cpu")
    if not state.get("research_only") or state.get("architecture") != "copy-augmented-transformer" or state["vocab_size"] != len(tokenizer):
        raise ValueError("not a matching copy research checkpoint")
    ids = tokenizer.encode(normalize(text.strip()))
    if not ids or len(ids) > MAX_TOKENS or tokenizer.unk_id() in ids:
        raise ValueError("input outside checkpoint vocabulary or length")
    model = CopyTranslator(len(tokenizer)); model.load_state_dict(state["state_dict"]); model.eval()
    src = torch.tensor([[BOS, *ids, EOS]])
    seq = torch.tensor([[BOS]])
    with torch.no_grad():
        memory, padding = model.encode(src)
        for _ in range(MAX_TOKENS + 1):
            logits = model.decode(src, seq, memory, padding)[0, -1]
            logits[PAD] = logits[BOS] = float("-inf")
            token = int(logits.argmax())
            if token == EOS:
                output = seq[0, 1:].tolist()
                if not output or tokenizer.unk_id() in output:
                    raise ValueError("candidate not recognized")
                return {"research_only": True, "direction": state["direction"], "candidate": tokenizer.decode(output),
                        "status": "unvalidated_text_candidate", "warning": "Não utilizar como tradução validada em atendimento."}
            seq = torch.cat([seq, torch.tensor([[token]])], dim=1)
    raise ValueError("incomplete candidate")

if __name__ == "__main__":
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--model-dir", required=True, type=Path); p.add_argument("text");a=p.parse_args()
    torch.set_num_threads(2)
    print(json.dumps(run(a.model_dir,a.text),ensure_ascii=False))
