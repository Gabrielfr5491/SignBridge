"""Train, test and export the network of letter_reader.py.

    python train_letter_reader.py export reader.pt ../models/libras-letters.onnx --version 2026.12.7
    python train_letter_reader.py fixture ../tests/SignBridge.Tests/Fixtures
"""

from __future__ import annotations

import argparse
import json
import re
import unicodedata
from pathlib import Path

import numpy as np
import torch

from letter_reader import (
    EVIDENCE, FEWEST, GAP, LETTERS, MARGIN, OPTIONS, QUIET, RIGHT_HAND, LetterReader, LetterReaderFile, log_probabilities)

WORDS = Path(__file__).with_name("spelled_words.txt")
ATTRIBUTION = (
    "Trained on Spanish Sign Language fingerspelling, doi:10.5281/zenodo.15797079, CC BY 4.0; LSFB-CONT, University of "
    "Namur, https://lsfb.info.unamur.be, CC BY-NC-SA 4.0; the Libras alphabet of Synae, doi:10.5281/zenodo.20724677, "
    "CC BY 4.0; Libras Signbank, UFSC, CC BY-NC-SA 4.0; LIBRAS-EQT-UECE, CC BY-NC 4.0; ASL Now fingerspelling, MIT; and "
    "the VLibras avatar dictionary, LAViD-UFPB, GPL-3.0. Non-commercial use only."
)


def letters_of(word: str) -> str:
    """The letters somebody makes to spell it. Only the cedilla has a letter of its own in Libras."""
    word = word.upper().replace("Ç", "\0")
    word = "".join(c for c in unicodedata.normalize("NFD", word) if not unicodedata.combining(c)).replace("\0", "Ç")
    return re.sub(f"[^{LETTERS}]", "", word)


def spelled_words(path: Path) -> list[str]:
    lines = path.read_text(encoding="utf-8").splitlines()
    return [word.replace("_", " ") for line in lines if not line.startswith("#") for word in line.split()]


def write_onnx(reader: LetterReader, words: list[str], version: str, path: Path) -> None:
    import onnx
    import onnxruntime as ort

    model = LetterReaderFile(reader).eval()
    path.parent.mkdir(parents=True, exist_ok=True)
    torch.onnx.export(model, (torch.zeros(1, 40, 162),), str(path), input_names=["frames"], output_names=["answers"],
                      dynamic_axes={"frames": {1: "time"}, "answers": {1: "time"}}, opset_version=17, dynamo=False)
    graph = onnx.load(path)
    settings = {
        "version": version, "letters": LETTERS, "quiet": QUIET, "gap": GAP, "fewest": FEWEST, "evidence": EVIDENCE,
        "margin": MARGIN, "options": OPTIONS, "words": [{"letters": letters_of(word), "text": word} for word in words],
        "attribution": ATTRIBUTION}
    onnx.helper.set_model_props(graph, {"signbridge": json.dumps(settings, ensure_ascii=False)})
    onnx.checker.check_model(graph)
    onnx.save(graph, path)
    session = ort.InferenceSession(str(path), providers=["CPUExecutionProvider"])
    for count in (3, 30, 240):
        frames = np.random.default_rng(count).normal(0, 0.5, (1, count, 162)).astype(np.float32)
        frames[:, count // 2, 3 * RIGHT_HAND :] = 0  # a frame in which the camera lost the hand
        with torch.no_grad():
            expected = model(torch.from_numpy(frames)).numpy()
        worst = float(np.abs(session.run(None, {"frames": frames})[0] - expected).max())
        if worst > 1e-3:
            raise RuntimeError(f"ONNX output differs from PyTorch by {worst}.")


def write_fixture(folder: Path) -> None:
    """A small untrained network and what it answers, to check that the server prepares its input the same way."""
    torch.manual_seed(5)
    reader = LetterReader(width=8, layers=1).eval()
    write_onnx(reader, ["Ana", "Bia", "Conceição", "Gabriel", "José", "São Paulo", "conta"], "test",
               folder / "tiny-libras-letters.onnx")
    count = 24
    wave = np.sin(np.linspace(0, 6, count))[:, None]
    frames = np.zeros((count, 162), np.float32)
    frames[:, 0], frames[:, 3], frames[:, 7], frames[:, 10] = 0.5, -0.5, -0.7, -0.7
    frames[:, 15:17] = np.concatenate([-0.5 + 0.1 * wave, 0.1 + 0.2 * wave], 1)  # right wrist
    fingers = np.arange(21)
    frames[:, 99::3] = frames[:, 15:16] + 0.03 * (fingers % 4) * wave
    frames[:, 100::3] = frames[:, 16:17] + 0.02 * fingers
    frames[:, 101::3] = 0.05 * np.cos(fingers + wave)
    answer = log_probabilities(reader, frames.round(4))
    (folder / "tiny-libras-letters.json").write_text(json.dumps(
        {"frames": frames.round(4).tolist(), "expected": answer.round(5).tolist()}), encoding="utf-8")


def restore(path: Path) -> LetterReader:
    stored = torch.load(path, weights_only=True)
    reader = LetterReader(**stored["size"])
    reader.load_state_dict(stored["state"])
    return reader.eval()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    command = commands.add_parser("export")
    command.add_argument("reader", type=Path)
    command.add_argument("output", type=Path)
    command.add_argument("--version", required=True)
    command = commands.add_parser("fixture")
    command.add_argument("folder", type=Path)
    args = parser.parse_args()
    if args.command == "export":
        write_onnx(restore(args.reader), spelled_words(WORDS), args.version, args.output)
    else:
        write_fixture(args.folder)


if __name__ == "__main__":
    main()
