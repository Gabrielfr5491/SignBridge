"""Pesquisa local. Revise as glosas de cada turno antes de pedir português."""

import argparse
from pathlib import Path
from tempfile import TemporaryDirectory

import numpy as np
import torch

from infer_continuous_libras import infer

# Display labels for the MINDS pilot, not a linguistic alignment with VLibrasBD.
LABELS = {
    "NOUN_BATHROOM": "BANHEIRO",
    "NUM_FIVE": "CINCO",
    "NOUN_FEAR": "MEDO",
    "NOUN_VACCINE": "VACINA",
}


def review(turns, translate, ask=input, show=print):
    for turn in turns:
        labels = " ".join(LABELS.get(g, g) for g in turn["glosses"])
        show(f"Turno {turn['turn']} · hipótese visual · {labels or 'sem resultado'}")
        edited = ask(
            "Digite as glosas revisadas ou pressione Enter para pular. "
        ).strip()
        if not edited:
            continue
        try:
            result = translate(edited)
        except ValueError as error:
            show(f"Sem sugestão de texto. {error}")
            continue
        if result["direction"] != "gloss-to-pt":
            raise ValueError("É necessário o modelo de glosas para português.")
        show(f"Português para revisão · {result['candidate']}")


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--visual", required=True, type=Path)
    parser.add_argument("--texto", required=True, type=Path)
    parser.add_argument("--beam", type=int, choices=range(1, 9), default=1)
    parser.add_argument("--holistic", type=Path, help="Modelo MediaPipe para vídeos")
    parser.add_argument("turnos", nargs="+", type=Path)
    args = parser.parse_args()
    if any(f.suffix.lower() != ".npy" for f in args.turnos) and not args.holistic:
        parser.error("Para vídeos, informe --holistic.")
    from infer_text_gloss_subword import run

    torch.set_num_threads(2)
    print(
        "Experimental. Quatro sinais, sem contexto entre turnos. Pode omitir ou inventar termos."
    )
    with TemporaryDirectory() as directory:
        turns = []
        for index, file in enumerate(args.turnos):
            if file.suffix.lower() == ".npy":
                turns.append(file)
            else:
                from extract_phrase_frames import extract

                target = Path(directory) / f"{index}.npy"
                np.save(target, extract(file, args.holistic))
                turns.append(target)
        result = infer(args.visual, turns)
    review(result["turns"], lambda text: run(args.texto, text, args.beam))


if __name__ == "__main__":
    main()
