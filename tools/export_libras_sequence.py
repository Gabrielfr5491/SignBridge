"""Export the continuous recognizer to one ONNX file, with its sentences and decoding settings inside.

    python export_libras_sequence.py run/final.pt ../models/libras-sequence.onnx --version 2026.12
    python export_libras_sequence.py --fixture ../tests/SignBridge.Tests/Fixtures

The fixture is a tiny model of invented movements with the answers of the Python decoder, so the .NET test
can check parity without any recording of a real person.
"""

from __future__ import annotations

import argparse
import json
import tempfile
from pathlib import Path
from typing import Sequence

import numpy as np
import onnx
import onnxruntime as ort
import torch

from libras_decoder import FOREIGN_SIGN, MIN_CONFIDENCE, WEAKEST_SIGN, SentenceDecoder, StreamingTranslator
from libras_sequence import BLANK_TOKEN, FPS, SequenceRecognizer, change_tempo, resample_to_fps, with_rest

TEXTS = Path(__file__).with_name("uece_sentence_texts.json")
SIGN_TEXTS = Path(__file__).with_name("sign_texts.json")  # signs of sign_priority.txt that are still to be recorded
ATTRIBUTION = (
    "Trained on landmarks extracted from LIBRAS-EQT-UECE, doi:10.5281/zenodo.21398895, CC BY-NC 4.0, "
    "and MINDS-Libras, doi:10.5281/zenodo.2667329, CC BY 4.0. "
    "Non-commercial use only."
)
DEFAULTS = {"entryPenalty": 6.0, "margin": 5.0, "temperature": 2.0, "minConfidence": MIN_CONFIDENCE,
            "weakestSign": WEAKEST_SIGN, "foreignSign": FOREIGN_SIGN,
            "lookahead": 8, "stride": 4, "window": 240, "pause": 4}


def write_onnx(model: SequenceRecognizer, metadata: dict, path: Path) -> float:
    """Returns the largest difference between PyTorch and ONNX Runtime over several stream lengths."""
    model.eval()
    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as folder:
        raw = Path(folder) / "raw.onnx"
        torch.onnx.export(
            model, (torch.zeros(1, 40, 162),), str(raw), input_names=["frames"], output_names=["log_probs"],
            dynamic_axes={"frames": {1: "time"}, "log_probs": {1: "time"}}, opset_version=17, dynamo=False,
        )
        graph = onnx.load(raw)
    onnx.helper.set_model_props(graph, {"signbridge": json.dumps(metadata, ensure_ascii=False)})
    onnx.checker.check_model(graph)
    onnx.save(graph, path)
    session = ort.InferenceSession(str(path), providers=["CPUExecutionProvider"])
    rng = np.random.default_rng(0)
    worst = 0.0
    for length in (1, 9, 40, 257):
        frames = rng.normal(0, 0.5, (1, length, 162)).astype(np.float32)
        with torch.no_grad():
            expected = model(torch.from_numpy(frames)).numpy()
        worst = max(worst, float(np.abs(session.run(None, {"frames": frames})[0] - expected).max()))
    if worst > 1e-3:
        raise RuntimeError(f"ONNX output differs from PyTorch by {worst}.")
    return worst


def metadata_for(vocabulary: Sequence[str], sentences: Sequence[Sequence[str]],
                 texts: dict[str, Sequence[str]], version: str, **settings) -> dict:
    if missing := ["_".join(s) for s in sentences if "_".join(s) not in texts]:
        raise ValueError(f"Write the Portuguese and English text of these entries in {TEXTS.name}: {missing}")
    index = {gloss: i for i, gloss in enumerate(vocabulary)}
    entries = []
    for sentence in sentences:
        portuguese, english = texts["_".join(sentence)]
        entries.append({"glosses": [index[g] for g in sentence], "gloss": " ".join(sentence),
                        "pt": portuguese, "en": english})
    return {"version": version, "fps": FPS, "classes": len(vocabulary), "context": StreamingTranslator.CONTEXT,
            **DEFAULTS, **settings, "sentences": entries}


def translator(path: Path) -> tuple[StreamingTranslator, dict]:
    """The exported file running with the Python decoder, configured only by its own metadata."""
    session = ort.InferenceSession(str(path), providers=["CPUExecutionProvider"])
    data = json.loads(session.get_modelmeta().custom_metadata_map["signbridge"])
    decoder = SentenceDecoder([tuple(s["glosses"]) for s in data["sentences"]], data["entryPenalty"], data["temperature"],
                              data["weakestSign"], data["foreignSign"])
    return StreamingTranslator(
        lambda frames: session.run(None, {"frames": frames[None]})[0][0],
        decoder, data["margin"], data["lookahead"], data["stride"], data["window"], data["pause"],
    ), data


def _toy_stream(glosses: Sequence[int], rng: np.random.Generator) -> np.ndarray:
    """Invented movements: each gloss takes the right hand to its own place and opens it a different amount."""
    places = {0: (0.3, -1.2, 0.1), 1: (0.2, 0.5, 0.4), 2: (-0.5, -0.1, 0.5), 3: (0.9, 0.1, 0.2)}
    keys = [0, *glosses, 0]
    route = np.concatenate([
        np.linspace(places[a], places[b], 6, endpoint=False) if a != b else np.repeat([places[a]], 6, 0)
        for a, b in zip(keys, keys[1:])
    ] + [np.repeat([places[0]], 6, 0)])
    opening = np.concatenate([np.repeat(0.05 + 0.1 * k, 6) for k in keys])[: len(route)]
    frames = np.zeros((len(route), 162), np.float32)
    frames[:, 0], frames[:, 3] = 0.5, -0.5
    frames[:, 10] = -0.6  # right elbow: only the resting place is below it
    frames[:, 15:18] = route
    finger = np.stack([np.linspace(0, 1, 21), np.linspace(0, 0.5, 21) ** 2, np.zeros(21)], 1)
    frames[:, 99:162] = (route[:, None] + opening[:, None, None] * finger).reshape(len(route), -1)
    return (frames + rng.normal(0, 0.004, frames.shape) * (frames != 0)).astype(np.float32)


def write_fixture(folder: Path) -> None:
    torch.manual_seed(3)
    rng = np.random.default_rng(3)
    vocabulary = [BLANK_TOKEN, "UM", "DOIS", "TRES"]
    known = [(1, 2), (3,), (3, 1, 3)]  # "3" stays open to "3 1 3" until the hands come down
    model = SequenceRecognizer(len(vocabulary), width=24, dropout=0.0)
    optimizer = torch.optim.Adam(model.parameters())
    schedule = torch.optim.lr_scheduler.OneCycleLR(optimizer, 0.006, total_steps=500)
    for _ in range(500):
        targets = [[g for p in rng.integers(0, 3, rng.integers(0, 4)) for g in known[p]] for _ in range(16)]
        streams = [
            torch.from_numpy(with_rest(change_tempo(_toy_stream(t, rng), float(rng.uniform(0.6, 1.3))), rng, 60)) for t in targets
        ]
        lengths = torch.tensor([len(s) for s in streams])
        loss = torch.nn.functional.ctc_loss(
            model(torch.nn.utils.rnn.pad_sequence(streams, batch_first=True), lengths).transpose(0, 1),
            torch.tensor([g for t in targets for g in t], dtype=torch.long), lengths, torch.tensor([len(t) for t in targets]),
        )
        optimizer.zero_grad()
        loss.backward()
        torch.nn.utils.clip_grad_norm_(model.parameters(), 1.0)
        optimizer.step()
        schedule.step()
    print(f"toy loss {float(loss):.4f}")
    texts = {"UM_DOIS": ("Um dois.", "One two."), "TRES": ("Três.", "Three."), "TRES_UM_TRES": ("Três um três.", "Three one three.")}
    path = folder / "tiny-libras-sequence.onnx"
    data = metadata_for(vocabulary, [[vocabulary[g] for g in s] for s in known], texts, "fixture", window=60, entryPenalty=1.0)
    write_onnx(model, data, path)

    order = [1, 0, 2, 0, 0, 1, 1]  # the last sign goes on for so long that the network sees it twice
    frames = np.round(_toy_stream([g for p in order for g in known[p]], rng), 3)
    # A camera does not deliver frames at an even rate.
    times = np.round(np.cumsum(rng.uniform(25, 95, len(frames)))).astype(int)
    reader, _ = translator(path)
    found = [s for frame in resample_to_fps(frames, times) for s in reader.push(frame)]
    live = len(found)
    found += reader.finish()
    columns = np.flatnonzero(frames.any(axis=0))
    (folder / "tiny-libras-sequence.json").write_text(json.dumps({
        "times": times.tolist(), "columns": columns.tolist(),
        "frames": [[round(float(v), 3) for v in row] for row in frames[:, columns]],
        "live": live,
        "expected": [{"text": data["sentences"][s.sentence]["pt"], "confidence": round(s.confidence, 5)} for s in found],
    }, ensure_ascii=False) + "\n", encoding="utf-8")
    print("signed", order, "read", [s.sentence for s in found], "while signing", live)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("checkpoint", type=Path, nargs="?")
    parser.add_argument("output", type=Path, nargs="?")
    parser.add_argument("--version", default="dev")
    parser.add_argument("--settings", type=json.loads, default={}, help="JSON that overrides the decoding defaults.")
    parser.add_argument("--fixture", type=Path)
    args = parser.parse_args()
    if args.fixture:
        write_fixture(args.fixture)
        return
    if not args.checkpoint or not args.output:
        parser.error("Give a checkpoint and an output file, or --fixture.")
    if unknown := set(args.settings) - set(DEFAULTS):
        parser.error(f"Unknown settings: {sorted(unknown)}")
    saved = torch.load(args.checkpoint, weights_only=True)
    model = SequenceRecognizer(len(saved["vocabulary"]), width=saved["width"])
    model.load_state_dict(saved["state"])
    texts = {k: v for file in (SIGN_TEXTS, TEXTS) for k, v in json.loads(file.read_text(encoding="utf-8")).items()}
    data = metadata_for(saved["vocabulary"], saved["sentences"], texts, args.version, attribution=ATTRIBUTION, **args.settings)
    difference = write_onnx(model, data, args.output)
    print(f"{args.output}: {args.output.stat().st_size / 1e6:.1f} MB, {len(data['sentences'])} sentences, parity {difference:.1e}")


if __name__ == "__main__":
    main()
