"""Train, test and export the network of sign_splitter.py.

    # First only with conversations, then also with Libras signs put in a row, cut by the first network:
    python train_sign_splitter.py train first.pt signs_folder
    python sign_clips.py signs_folder first.pt minds.npz synae.npz signedu.npz signbank.npz --avatar signs.npz
    python train_sign_splitter.py train second.pt signs_folder --start first.pt --libras avatar signbank synae minds signedu
    # And then also with real sentences, in which the second one found the signs:
    python cut_sentence_signs.py signs_folder second.pt ../models/libras-sequence.onnx world.npz
    python train_sign_splitter.py train splitter.pt signs_folder --start second.pt --sentences \\
        --libras avatar signbank synae minds signedu
    python train_sign_splitter.py test splitter.pt signs_folder
    python train_sign_splitter.py export splitter.pt ../models/libras-segments.onnx --version 2026.12.1
    python train_sign_splitter.py fixture ../tests/SignBridge.Tests/Fixtures

signs_folder holds lsfb.npy and .json, from extract_foreign_signs.py. One conversation partner in ten is left out of
the training for the test. With ``--sentences --fold 0`` (or 1), so are half of the people of the sentences and half of
the sentences, and ``test --fold`` reads the ones that both are left out of.
"""

from __future__ import annotations

import argparse
import json
import time
from pathlib import Path
from typing import Callable, Protocol, Sequence

import numpy as np
import torch
import torch.nn.functional as F
from torch import nn

from cut_sentence_signs import load
from libras_sequence import FPS, transition
from sign_clips import HALF_SPEED, SignClips, camera_view, restore_splitter
from sign_matcher import DEGREES, HAND_POINTS, MOMENTS, SIDES, _lowered, _rotations
from sign_splitter import INSIDE, MARGIN, SHORTEST, START, SignSplitter, SplitterFile, cuts, pieces, probabilities
from train_sign_matcher import fold_of_person, fold_of_sentence

STREAM_FPS = 25  # of lsfb.npy
WINDOW = 128  # frames of the camera in a training example
ROW_SHARE, SENTENCE_SHARE = 0.4, 0.3  # of the training examples; the rest are conversations of LSFB
ATTRIBUTION = (
    "Trained on LSFB-CONT, University of Namur, https://lsfb.info.unamur.be, CC BY-NC-SA 4.0; Libras Signbank, "
    "UFSC, CC BY-NC-SA 4.0; MINDS-Libras, doi:10.5281/zenodo.2667329, CC BY 4.0; Synae, doi:10.5281/zenodo.20724652, "
    "CC BY 4.0; SignEdu-LIBRAS, doi:10.5281/zenodo.24954075, CC BY 4.0; LIBRAS-EQT-UECE, doi:10.5281/zenodo.21398895, "
    "CC BY-NC 4.0; and the VLibras avatar dictionary, LAViD-UFPB, GPL-3.0. Non-commercial use only."
)
Example = tuple[np.ndarray, np.ndarray]  # frames, and for each one whether it is inside a sign and whether one starts there


class Examples(Protocol):
    def window(self, count: int, rng: np.random.Generator) -> Example: ...


class Conversations:
    """Recordings of LSFB with the first and last frame of every sign, at the camera's rate."""

    RATE = STREAM_FPS / FPS

    def __init__(self, folder: Path) -> None:
        self.frames = np.load(folder / "lsfb.npy", mmap_mode="r")
        self.recordings = json.loads((folder / "lsfb.json").read_text(encoding="utf-8"))["recordings"]
        self.signs = [np.array([[a / self.RATE, b / self.RATE] for a, b, _ in r["signs"]]) for r in self.recordings]
        self.people = np.array([r["person"] for r in self.recordings])
        everyone = sorted(set(self.people))
        self.left_out = set(np.random.default_rng(5).permutation(everyone)[: len(everyone) // 10])

    def length(self, recording: int) -> int:
        return int((self.recordings[recording]["last"] - self.recordings[recording]["first"] + 1) / self.RATE)

    def window(self, recording: int, start: float, count: int, speed: float = 1.0) -> Example:
        """0.5 is half the speed."""
        first, last = self.recordings[recording]["first"], self.recordings[recording]["last"]
        places = np.clip(((start + np.arange(count) * speed) * self.RATE).round().astype(int), 0, last - first)
        frames = np.asarray(self.frames[first + places[0] : first + places[-1] + 1], np.float32)[places - places[0]]
        wanted = np.zeros((count, 2), np.float32)
        for a, b in (self.signs[recording] - start) / speed:
            if b < 0 or a > count:
                continue
            wanted[max(0, round(a)) : min(count, round(b)) + 1, 0] = 1
            if 0 <= round(a) < count:
                wanted[round(a), 1] = 1
        return frames, wanted


def in_a_row(piece: Callable[[], Example], count: int, rng: np.random.Generator) -> Example:
    """One after the other. Between two of them, the hands take up to five frames to get to the next one."""
    skipped = rng.integers(12)
    frames, wanted = [], []
    while sum(map(len, frames)) < count + 12:
        seen, answer = piece()
        if frames:
            between = int(rng.integers(0, 6))
            frames.append(transition(frames[-1][-1], seen[0], between))
            wanted.append(np.zeros((between, 2), np.float32))
        frames.append(seen)
        wanted.append(answer)
    return np.concatenate(frames)[skipped : skipped + count], np.concatenate(wanted)[skipped : skipped + count]


class LibrasRow:
    """Libras signs recorded one by one, put in a row as in a conversation. One piece each, whatever repeats inside."""

    def __init__(self, folder: Path, names: Sequence[str]) -> None:
        self.sources = [(name, SignClips.load(folder, [name])) for name in names]
        shares = np.array([2.0 if name in ("avatar", "signbank") else 1.0 for name in names])
        self.shares = shares / shares.sum()

    def _sign(self, name: str, clips: SignClips, speed: float, rng: np.random.Generator) -> Example:
        clip = rng.integers(len(clips.signs))
        (low, high), (a, b) = clips.raised[clip], clips.itself[clip]
        before, after = rng.uniform(0, 3, 2)
        first, last = max(low, a - before), min(high, b + after)
        rate = 0.5 if name in HALF_SPEED else 1.0
        places = np.linspace(first, last, max(3, round((last - first) / (rate * speed))) + 1)
        frames = np.asarray(clips.streams[name][places.round().astype(int)], np.float32)
        inside = (places >= a - 0.5) & (places <= b + 0.5)
        wanted = np.zeros((len(frames), 2), np.float32)
        wanted[:, 0] = inside
        wanted[inside.argmax(), 1] = 1
        return camera_view(frames) if name == "avatar" else frames, wanted

    def window(self, count: int, rng: np.random.Generator) -> Example:
        name, clips = self.sources[rng.choice(len(self.sources), p=self.shares)]
        speed = np.exp(rng.uniform(np.log(0.6), np.log(1.5)))
        return in_a_row(lambda: self._sign(name, clips, speed, rng), count, rng)


class LibrasSentences:
    """Real sentences, from cut_sentence_signs.py: only the ones in which every sign was clearly seen."""

    def __init__(self, folder: Path, fold: int | None = None) -> None:
        self.known, self.left_out = [], []
        for sentence in load(folder):
            out = {fold_of_person(sentence.person) == fold, fold_of_sentence(sentence.text) == fold}
            if sentence.complete and len(out) == 1:
                (self.left_out if True in out else self.known).append(sentence)

    def _sentence(self, speed: float, rng: np.random.Generator) -> Example:
        sentence = self.known[rng.integers(len(self.known))]
        places = np.arange(0, len(sentence.frames) - 0.5, speed)
        frames = np.asarray(sentence.frames, np.float32)[places.round().astype(int)]
        wanted = np.zeros((len(frames), 2), np.float32)
        for _, (a, b) in sentence.signs:
            inside = (places >= a - 0.5) & (places <= b + 0.5)
            wanted[inside, 0] = 1
            wanted[inside.argmax(), 1] = 1
        return frames, wanted

    def window(self, count: int, rng: np.random.Generator) -> Example:
        speed = np.exp(rng.uniform(np.log(0.7), np.log(1.4)))
        return in_a_row(lambda: self._sentence(speed, rng), count, rng)


def disturb(points: torch.Tensor) -> torch.Tensor:
    """Another body in front of another camera, which loses the hands now and then."""
    batch, steps = points.shape[:2]
    out = points.clone()
    lowered = [_lowered(points, wrist, elbow) for wrist, elbow, _ in SIDES]
    for wrist, elbow, first in SIDES:
        hand = points[:, :, first : first + HAND_POINTS]
        root = hand[:, :, :1]
        reach = 1 + (torch.rand(batch, 1, 3) - 0.5) * 0.4
        offset = torch.randn(batch, 1, 3) * 0.1
        tilt = _rotations(torch.randn(batch, 3) * 12 * DEGREES).transpose(1, 2)
        shape = ((hand - root).reshape(batch, -1, 3) @ tilt).reshape(batch, steps, HAND_POINTS, 3)
        shape = shape * (1 + (torch.rand(batch) - 0.5) * 0.3)[:, None, None, None]
        noise = torch.randn(batch, steps, HAND_POINTS, 3) * 0.008
        out[:, :, first : first + HAND_POINTS] = shape + (root[:, :, 0] * reach + offset)[:, :, None] + noise
        out[:, :, wrist] = points[:, :, wrist] * reach + offset
        out[:, :, elbow] = points[:, :, elbow] * (1 + (torch.rand(batch, 1, 3) - 0.5) * 0.3) + 0.4 * offset
    camera = _rotations(torch.randn(batch, 3) * torch.tensor([6.0, 10.0, 5.0]) * DEGREES).transpose(1, 2)
    out = (out.reshape(batch, -1, 3) @ camera).reshape(batch, steps, -1, 3)
    out = out * (1 + (torch.rand(batch) - 0.5) * 0.2)[:, None, None, None]
    out[:, :, :, 2] *= torch.where(torch.rand(batch) < 0.2, 0.3, 1.0)[:, None, None]
    moment = torch.arange(steps)[None]
    for side, (_, _, first) in enumerate(SIDES):
        hidden = (torch.rand(batch, 1) < 0.8) & lowered[side]
        for _ in range(2):
            lost = (torch.rand(batch, 1) * steps).long()
            hidden = hidden | ((moment >= lost) & (moment < lost + (torch.rand(batch, 1) * 6).long()))
        was_seen = (points[:, :, first : first + HAND_POINTS].abs().sum((2, 3)) > 0) & ~hidden
        out[:, :, first : first + HAND_POINTS] *= was_seen[:, :, None, None]
    return out


def train(conversations: Conversations, others: Sequence[tuple[Examples, float]], steps: int, start: SignSplitter | None = None,
          batch: int = 32, seed: int = 0, **size: int) -> SignSplitter:
    """``others``: more examples, and the share of each batch that they are."""
    rng = np.random.default_rng(seed)
    torch.manual_seed(seed)
    known = [k for k, person in enumerate(conversations.people) if person not in conversations.left_out]
    shares = np.array([conversations.length(k) for k in known], float)
    shares /= shares.sum()
    splitter = start or SignSplitter(**size)
    rate = 1e-3 if start else 2e-3
    optimizer = torch.optim.AdamW(splitter.parameters(), rate, weight_decay=0.02)
    schedule = torch.optim.lr_scheduler.OneCycleLR(optimizer, rate, total_steps=steps, pct_start=0.1)
    started = time.time()

    def conversation() -> Example:
        k = known[rng.choice(len(known), p=shares)]
        speed = np.exp(rng.uniform(np.log(0.35), np.log(1.1)))  # these conversations are fast
        return conversations.window(k, rng.uniform(0, max(1, conversations.length(k) - WINDOW * speed)), WINDOW, speed)

    limits = np.cumsum([share for _, share in others])
    for step in range(steps):
        kinds = np.searchsorted(limits, rng.random(batch), side="right")
        frames, wanted = zip(*(others[kind][0].window(WINDOW, rng) if kind < len(others) else conversation() for kind in kinds))
        points = disturb(torch.from_numpy(np.stack(frames)).view(batch, WINDOW, 54, 3))
        inside, starts = torch.from_numpy(np.stack(wanted)).unbind(2)
        beside = torch.maximum(F.pad(starts[:, 1:], (0, 1)), F.pad(starts[:, :-1], (1, 0)))
        with torch.autocast("cpu", torch.bfloat16):
            answer = splitter.train()(points)
        answer = answer.float()
        loss = F.binary_cross_entropy_with_logits(answer[:, :, 0], inside) + 0.5 * F.binary_cross_entropy_with_logits(
            answer[:, :, 1], torch.maximum(starts, 0.5 * beside), pos_weight=torch.tensor(5.0))
        optimizer.zero_grad()
        loss.backward()
        nn.utils.clip_grad_norm_(splitter.parameters(), 1.0)
        optimizer.step()
        schedule.step()
        if step % 250 == 0 or step == steps - 1:
            print(f"step {step} loss {loss.item():.3f} {time.time() - started:.0f} s", flush=True)
    return splitter.eval()


def overlap(sign: tuple[float, float], piece: tuple[int, int]) -> float:
    """Of the time that any of them takes, how much they share. The last frame belongs to the piece, not to the sign."""
    (a, b), (c, d) = sign, piece
    return (min(b, d + 1) - max(a, c)) / (max(b, d + 1) - min(a, c))


def evaluate(splitter: SignSplitter, conversations: Conversations, longest: int = 1500) -> dict[str, float]:
    """People left out of the training: signs found, and starts within two frames of the annotated one."""
    signs = found = matched = starts = right_starts = 0
    for k in (k for k, person in enumerate(conversations.people) if person in conversations.left_out):
        count = min(longest, conversations.length(k))
        frames, _ = conversations.window(k, 0, count)
        wanted = [(a, b) for a, b in conversations.signs[k] if b < count]
        cut = pieces(probabilities(splitter, frames), start=0.35)
        signs, found, used = signs + len(wanted), found + len(cut), set()
        for sign in wanted:
            shares = [overlap(sign, piece) for piece in cut]
            if shares and max(shares) >= 0.5 and (best := int(np.argmax(shares))) not in used:
                used.add(best)
        matched += len(used)
        firsts = np.array([c for c, _ in cut])
        if len(firsts) and wanted:
            starts += sum(np.abs(firsts - a).min() <= 2 for a, _ in wanted)
            right_starts += sum(np.abs(np.array(wanted)[:, 0] - c).min() <= 2 for c in firsts)
    return {"pieces per sign": found / signs, "signs matched": matched / signs, "pieces matched": matched / found,
            "starts found": starts / signs, "starts right": right_starts / found}


def evaluate_sentences(splitter: SignSplitter, sentences: LibrasSentences) -> dict[str, float]:
    """Sentences left out of the training, signed by people left out of it."""
    signs = found = matched = 0
    for sentence in sentences.left_out:
        cut = cuts(splitter, np.asarray(sentence.frames, np.float32))
        signs, found = signs + len(sentence.signs), found + len(cut)
        matched += sum(any(overlap((a, b + 1), piece) >= 0.5 for piece in cut) for _, (a, b) in sentence.signs)
    return {"pieces per sign": found / signs, "signs in one piece": matched / signs}


def write_onnx(splitter: SignSplitter, version: str, path: Path) -> None:
    import onnx
    import onnxruntime as ort

    model = SplitterFile(splitter).eval()
    path.parent.mkdir(parents=True, exist_ok=True)
    torch.onnx.export(model, (torch.zeros(1, 40, 162),), str(path), input_names=["frames"], output_names=["probabilities"],
                      dynamic_axes={"frames": {1: "time"}, "probabilities": {1: "time"}}, opset_version=17, dynamo=False)
    graph = onnx.load(path)
    settings = {"version": version, "inside": INSIDE, "start": START, "shortest": SHORTEST, "margin": MARGIN,
                "attribution": ATTRIBUTION}
    onnx.helper.set_model_props(graph, {"signbridge": json.dumps(settings, ensure_ascii=False)})
    onnx.checker.check_model(graph)
    onnx.save(graph, path)
    session = ort.InferenceSession(str(path), providers=["CPUExecutionProvider"])
    for count in (SHORTEST, 30, 200):
        frames = np.random.default_rng(count).normal(0, 0.5, (1, count, 162)).astype(np.float32)
        with torch.no_grad():
            expected = model(torch.from_numpy(frames)).numpy()
        worst = float(np.abs(session.run(None, {"frames": frames})[0] - expected).max())
        if worst > 1e-3:
            raise RuntimeError(f"ONNX output differs from PyTorch by {worst}.")


def write_fixture(folder: Path) -> None:
    """A small untrained network and what it answers, to check that the server prepares its input the same way."""
    torch.manual_seed(3)
    splitter = SignSplitter(width=8, layers=2).eval()
    write_onnx(splitter, "test", folder / "tiny-libras-segments.onnx")
    frames = np.zeros((MOMENTS, 162), np.float32)
    wave = np.sin(np.linspace(0, 6, MOMENTS))
    frames[:, 0], frames[:, 3], frames[:, 7], frames[:, 10] = 0.5, -0.5, -0.7, -0.7
    frames[:, 15], frames[:, 16] = -0.5, 0.1 + 0.3 * wave  # right wrist
    frames[:, 99::3], frames[:, 100::3] = -0.5, (0.1 + 0.3 * wave)[:, None] + np.linspace(0, 0.3, HAND_POINTS)
    answer = probabilities(splitter, frames)
    (folder / "tiny-libras-segments.json").write_text(json.dumps(
        {"frames": frames.round(4).tolist(), "expected": answer.round(5).tolist()}), encoding="utf-8")


def save(splitter: SignSplitter, path: Path, fold: int | None = None) -> None:
    size = {"width": splitter.leave.in_features, "layers": len(splitter.across_time)}
    torch.save({"state": splitter.state_dict(), "size": size, "fold": -1 if fold is None else fold}, path)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    command = commands.add_parser("train")
    command.add_argument("output", type=Path)
    command.add_argument("folder", type=Path)
    command.add_argument("--start", type=Path)
    command.add_argument("--libras", nargs="*", default=[])
    command.add_argument("--sentences", action="store_true")
    command.add_argument("--fold", type=int)
    command.add_argument("--steps", type=int, default=1200)
    command = commands.add_parser("test")
    command.add_argument("splitter", type=Path)
    command.add_argument("folder", type=Path)
    command.add_argument("--fold", type=int)
    command = commands.add_parser("export")
    command.add_argument("splitter", type=Path)
    command.add_argument("output", type=Path)
    command.add_argument("--version", required=True)
    command = commands.add_parser("fixture")
    command.add_argument("folder", type=Path)
    args = parser.parse_args()
    if args.command == "train":
        torch.set_num_threads(1)
        others = [(LibrasRow(args.folder, args.libras), ROW_SHARE)] if args.libras else []
        if args.sentences:
            others.append((LibrasSentences(args.folder, args.fold), SENTENCE_SHARE))
        start = restore_splitter(args.start) if args.start else None
        save(train(Conversations(args.folder), others, args.steps, start), args.output, args.fold)
    elif args.command == "test":
        splitter = restore_splitter(args.splitter)
        tests = {"Conversations of LSFB": evaluate(splitter, Conversations(args.folder))}
        if args.fold is not None:
            tests["Sentences in Libras"] = evaluate_sentences(splitter, LibrasSentences(args.folder, args.fold))
        for title, found in tests.items():
            print(title, *(f"{name}: {value:.2f}" for name, value in found.items()), sep="\n  ")
    elif args.command == "export":
        write_onnx(restore_splitter(args.splitter), args.version, args.output)
    else:
        write_fixture(args.folder)


if __name__ == "__main__":
    main()
