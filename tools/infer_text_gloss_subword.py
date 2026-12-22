"""Private experiment utility: text/gloss only, not a qualified Libras translation."""
import argparse
import json
from pathlib import Path
import sentencepiece as sp
import torch
from sentence_beam import decode
from train_text_gloss import BOS, EOS, MAX_TOKENS, SentenceTranslator

def run(model_dir: Path, text: str, beam: int = 1):
    model_path = model_dir / "candidate.pt"
    tokenizer = sp.SentencePieceProcessor(model_file=str(model_dir / "tokenizer.model"))
    checkpoint = torch.load(model_path, map_location="cpu", weights_only=True)
    if not checkpoint.get("research_only") or checkpoint["vocab_size"] != len(tokenizer):
        raise ValueError("Expected a matching research checkpoint and tokenizer")
    if checkpoint["direction"] not in ("gloss-to-pt", "pt-to-gloss"):
        raise ValueError("Unknown translation direction")
    ids = tokenizer.encode(text.strip())
    if tokenizer.unk_id() in ids:
        raise ValueError("Unrecognized source symbols; please review the glosses")
    if not ids or len(ids) > MAX_TOKENS:
        raise ValueError("Empty input or text outside the experimental length limit")
    model = SentenceTranslator(len(tokenizer), len(tokenizer))
    model.target = model.source
    model.load_state_dict(checkpoint["state_dict"])
    model.eval()
    with torch.no_grad():
        source = torch.tensor([[BOS, *ids, EOS]])
        result = []
        for index in decode(model, source, beam)[0, 1:].tolist():
            if index == EOS:
                if tokenizer.unk_id() in result or not result:
                    raise ValueError("Unrecognized tokens or empty candidate")
                return {
                    "research_only": True,
                    "direction": checkpoint["direction"],
                    "candidate": tokenizer.decode(result),
                    "status": "unvalidated_text_candidate",
                    "warning": "Não é tradução validada, reconhecimento de câmera ou animação.",
                }
            result.append(index)
    raise ValueError("Model did not finish the candidate; no translation returned")

if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--model-dir", type=Path, required=True)
    parser.add_argument("--beam", type=int, choices=range(1, 9), default=1)
    parser.add_argument("text")
    args = parser.parse_args()
    torch.set_num_threads(2)
    print(json.dumps(run(args.model_dir, args.text, args.beam), ensure_ascii=False))
