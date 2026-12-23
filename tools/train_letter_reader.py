"""Train and export the network of letter_reader.py. ``evaluate_letter_reader.py`` tests it.

    # Nobody wrote down where each letter of a word is, so a first network finds it, and the next ones learn from words
    # put together with those letters. spelling_folder is made by extract_spelling.py, signs_folder by sign_clips.py.
    python train_letter_reader.py train run/first.pt spelling_folder signs_folder avatar.npz uece.npz --epochs 8
    python train_letter_reader.py cut run/first.pt spelling_folder signs_folder uece.npz
    # To be tested with people who were left out of everything:
    python train_letter_reader.py train run/test.pt spelling_folder signs_folder avatar.npz uece.npz \\
        --leave-out SYNAE SIGNBANK "UECE 4" "UECE 5"
    # The published file:
    python train_letter_reader.py train run/all.pt spelling_folder signs_folder avatar.npz uece.npz --everything
    python train_letter_reader.py export run/all.pt ../models/libras-letters.onnx --version 2026.12.7
    python train_letter_reader.py fixture ../tests/SignBridge.Tests/Fixtures
"""

from __future__ import annotations

import argparse
import json
import time
from pathlib import Path
from typing import Iterator, Sequence

import numpy as np
import torch
from torch import nn

from letter_reader import (
    DIGITS, EVIDENCE, FEWEST, GAP, LETTERS, MARGIN, NONE, NUMBER, OPTIONS, QUIET, RIGHT_HAND, LetterReader, LetterReaderFile,
    log_probabilities)
from sign_matcher import DEGREES, _drift, _rotations
from spelled_clips import (
    BELGIAN, MOVING, NUMBER_OF, SAME_IN_BELGIUM, SAME_IN_SPAIN, SPANISH, TOKENS, Pool, Sample, SignFolder, SpelledInBelgium,
    SpelledInLibras, SpelledInSpain, cut_letters, letters_of, other_hand, save_letters)
from spelled_samples import batches, gather

WORDS = Path(__file__).with_name("spelled_words.txt")
MIX = {"composed": 108, "in_spain": 56, "in_belgium": 26, "nothing": 28, "in_brazil": 14, "number": 10, "sentence": 14}
BATCH, STEPS = 32, 300  # examples of a step, steps of an epoch
RATE, DECAY, EARLY = 1.6e-3, 0.03, 0.3
TURNS = (17.0, 30.0, 12.0)  # degrees: how differently two cameras see the same hand
SPAIN = [NONE] + [NUMBER_OF[letter] for letter in sorted(SAME_IN_SPAIN)] + [NUMBER_OF["es" + letter] for letter in SPANISH]
BELGIUM = [NONE] + [NUMBER_OF["fr" + letter if letter in BELGIAN else letter] for letter in LETTERS if letter != "Ç"]
LIBRAS = [NONE] + [NUMBER_OF[letter] for letter in LETTERS]
ATTRIBUTION = (
    "Trained on LSE-FS-UVigo, Ruanova Lea et al. 2025, Universidade de Vigo, doi:10.5281/zenodo.15797079, CC BY 4.0; LSFB, "
    "Fink et al. 2021, University of Namur, CC BY-NC-SA 4.0; LIBRAS-EQT-UECE, doi:10.5281/zenodo.21398895, CC BY-NC 4.0; "
    "Synae, doi:10.5281/zenodo.20724652 and the other records of the series, CC BY 4.0; the VLibras avatar dictionary, "
    "LAViD-UFPB, GPL-3.0; Libras Signbank, Quadros, R., versao 2.0, 2023, UFSC, CC BY-NC-SA 4.0; ASLNow!, sid220, 2023, MIT. "
    "Signs without letters also from MINDS-Libras, doi:10.5281/zenodo.2667329, CC BY 4.0; SignEdu-LIBRAS, "
    "doi:10.5281/zenodo.24954075, CC BY 4.0; SWL-LSE, doi:10.5281/zenodo.13691887, CC BY 4.0; BIM-SIGN Pose, "
    "doi:10.5281/zenodo.21631884, CC BY-NC 4.0; USL, doi:10.5281/zenodo.24916763, CC BY 4.0. Non-commercial use only."
)


def spelled_words(path: Path) -> list[str]:
    lines = path.read_text(encoding="utf-8").splitlines()
    return [word.replace("_", " ") for line in lines if not line.startswith("#") for word in line.split()]


# Training


def vary(hand: torch.Tensor) -> torch.Tensor:
    """(B, T, 21, 3) as if somebody else had moved it in front of another camera."""
    batch, count = hand.shape[:2]
    seen = (hand.abs().sum((2, 3)) > 0)[:, :, None, None]
    wrist = hand[:, :, :1]
    fingers = (hand - wrist)[:, :, 1:].unflatten(2, (5, 4))
    knuckles = fingers[:, :, :, :1]
    bent = _rotations(7 * DEGREES * torch.randn(batch, 1, 5, 3)).transpose(-1, -2)
    longer, wider = (1 + share * (torch.rand(batch, 1, 5, 1, 1) - 0.5) for share in (0.3, 0.15))
    fingers = (fingers - knuckles) @ bent * longer + knuckles * wider
    shape = torch.cat([torch.zeros_like(wrist), fingers.flatten(2, 3)], 2)
    turned = torch.randn(batch, 1, 3) * torch.tensor(TURNS) * DEGREES + _drift(batch, count, 3, 5 * DEGREES)
    shape = shape @ _rotations(turned).transpose(-1, -2)
    depth = 0.1 + 1.1 * torch.rand(batch, 1, 1, 1)  # the camera only guesses it
    shape = shape * torch.cat([torch.ones(batch, 1, 1, 2), depth], -1)
    shape = shape + torch.randn_like(shape) * 0.012 * torch.rand(batch, 1, 1, 1)
    place = wrist * (0.75 + 0.5 * torch.rand(batch, 1, 1, 1)) + torch.randn(batch, 1, 1, 3) * torch.tensor([0.12, 0.12, 0.1])
    place = place + _drift(batch, count, 3, 0.03)[:, :, None]
    closer = 0.75 + 0.5 * torch.rand(batch, 1, 1, 1)
    lost = torch.rand(batch, count) < 0.08 * (torch.rand(batch, 1) < 0.25)
    return (shape * closer + place) * (seen & ~lost[:, :, None, None])


Batch = tuple[torch.Tensor, torch.Tensor, torch.Tensor, list[list[int]]]


def pad(samples: Sequence[Sample]) -> Batch:
    lengths = [len(sample.hand) for sample in samples]
    hand = torch.zeros(len(samples), max(lengths), 21, 3)
    other = torch.zeros(len(samples), max(lengths), 3)
    for row, sample in enumerate(samples):
        hand[row, : lengths[row]] = torch.from_numpy(np.ascontiguousarray(sample.hand, np.float32))
        other[row, : lengths[row]] = torch.from_numpy(np.ascontiguousarray(sample.other, np.float32))
    return hand, other, torch.tensor(lengths), [list(sample.letters) for sample in samples]


class Supply(torch.utils.data.IterableDataset):
    """Another process puts the examples together while the network learns."""

    def __init__(self, sources: dict, seed: int) -> None:
        self.sources, self.seed = sources, seed

    def __iter__(self) -> Iterator[Batch]:
        torch.set_num_threads(1)
        samples = gather(**self.sources, rng=np.random.default_rng(self.seed))
        yield from map(pad, batches(samples, BATCH, MIX))


def train(sources: dict, path: Path, epochs: int, seed: int = 0) -> None:
    """The weights that are kept are the average of the last ones, which reads new people better than any of them."""
    torch.manual_seed(seed)
    reader = LetterReader(len(TOKENS))
    average = torch.optim.swa_utils.AveragedModel(reader, multi_avg_fn=torch.optim.swa_utils.get_ema_multi_avg_fn(0.998))
    optimizer = torch.optim.AdamW(reader.parameters(), RATE, weight_decay=DECAY)
    schedule = torch.optim.lr_scheduler.OneCycleLR(optimizer, RATE, total_steps=epochs * STEPS, pct_start=0.08)
    loss_of = nn.CTCLoss(zero_infinity=True, reduction="none")
    supply = iter(torch.utils.data.DataLoader(Supply(sources, 1000 * seed + 1), batch_size=None, num_workers=1,
                                              prefetch_factor=24))
    started, total = time.time(), 0.0
    for step in range(1, epochs * STEPS + 1):
        hand, other, lengths, letters = next(supply)
        counts = torch.tensor([len(word) for word in letters])
        every = torch.tensor([letter for word in letters for letter in word], dtype=torch.long)
        late, early = (loss_of(answers.log_softmax(-1).transpose(0, 1), every, lengths, counts)
                       for answers in reader(vary(hand), other))
        loss = ((late + EARLY * early) / torch.where(counts == 0, 8, counts.clamp(1, 6))).mean()
        optimizer.zero_grad()
        loss.backward()
        nn.utils.clip_grad_norm_(reader.parameters(), 1.0)
        optimizer.step()
        schedule.step()
        average.update_parameters(reader)
        total += float(loss.detach())
        if step % STEPS == 0:
            print(f"epoch {step // STEPS} loss {total / STEPS:.3f} {time.time() - started:.0f} s", flush=True)
            total = 0.0
            save(average.module, path, sources["left_out"])
            if step // STEPS % 2 == 0:
                save(average.module, path.with_name(f"{path.stem}-{step // STEPS}.pt"), sources["left_out"])


def save(reader: LetterReader, path: Path, left_out: Sequence[str]) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    size = {"answers": reader.leave.out_features, "width": reader.enter.out_features, "layers": reader.memory.num_layers}
    torch.save({"size": size, "state": reader.state_dict(), "left_out": list(left_out)}, path)


def restore(path: Path) -> LetterReader:
    stored = torch.load(path, weights_only=True)
    reader = LetterReader(**stored["size"])
    reader.load_state_dict(stored["state"])
    return reader.eval()


# Where each letter of a word is


@torch.no_grad()
def answers_among(reader: LetterReader, hand: np.ndarray, other: np.ndarray, tokens: Sequence[int]) -> np.ndarray:
    """(T, tokens): log-probabilities, when only these answers are possible."""
    hand, other = (torch.from_numpy(np.ascontiguousarray(part, np.float32))[None] for part in (hand, other))
    return reader(hand, other)[0][0, :, list(tokens)].log_softmax(-1).numpy()


def align(answers: np.ndarray, word: Sequence[int]) -> tuple[list[np.ndarray], float]:
    """The frames in which each letter is made, on the likeliest way through the whole word, and how likely it is."""
    states = np.array([NONE] + [state for letter in word for state in (letter, NONE)])
    here = np.arange(len(states))
    may_skip = np.zeros(len(states), bool)  # from one letter to the next one, if they are different
    may_skip[3::2] = states[3::2] != states[1:-2:2]
    total = np.full(len(states), -np.inf)
    total[:2] = answers[0, states[:2]]
    steps = np.zeros((len(answers), len(states)), int)
    for t in range(1, len(answers)):
        ways = np.stack([total, np.r_[-np.inf, total[:-1]], np.where(may_skip, np.r_[-np.inf, -np.inf, total[:-2]], -np.inf)])
        steps[t] = ways.argmax(0)
        total = ways[steps[t], here] + answers[t, states]
    state = len(states) - 1 if total[-1] > total[-2] else len(states) - 2
    likely, way = float(total[state]) / len(answers), np.zeros(len(answers), int)
    for t in range(len(answers) - 1, -1, -1):
        way[t] = state
        state -= steps[t, state]
    return [np.flatnonzero(way == 2 * place + 1) for place in range(len(word))], likely


def read(answers: np.ndarray) -> list[int]:
    best = answers.argmax(1)
    return [int(answer) for t, answer in enumerate(best) if answer != NONE and (t == 0 or best[t - 1] != answer)]


def cut(reader: LetterReader, spelling: Path, signs: SignFolder, uece: Path) -> None:
    """The letters of everybody who spelled whole words, for the words that are put together."""
    abroad: Pool = {}
    brazil: Pool = {}

    def keep(pool: Pool, letter: str, person: str, one) -> None:
        if one is not None:
            pool.setdefault(letter, {}).setdefault(person, []).append(one)

    spain, tried = SpelledInSpain(spelling / "spanish.npz"), 0
    in_libras = {"K": "P", **{letter: letter for letter in SAME_IN_SPAIN}}  # the K of Spain is the P of Libras
    for number, word in enumerate(spain.words):
        points, letters = spain.points(number), [SPAIN.index(token) for token in spain.tokens(number)]
        hand = points[:, RIGHT_HAND:]
        answers = answers_among(reader, hand, other_hand(points), SPAIN)
        places, likely = align(answers, letters)
        tried += 1
        if likely < -0.2 or read(answers) != letters:
            continue
        found = cut_letters(hand, word, [place.mean() for place in places], share=0.32, most=4, edge=1.5)
        for letter, one in zip(word, found):
            if letter in in_libras:
                keep(abroad, in_libras[letter], spain.people[number], one)
    belgium = SpelledInBelgium(signs)
    for number, place in belgium.words:
        word = belgium.spelled[number][place][2]
        sample = belgium.sample((number, place))
        if len(sample.letters) != len(word) or len(sample.hand) < 2 * len(word) + 1 or not sample.hand.any():
            continue
        letters = [BELGIUM.index(token) for token in sample.letters]
        answers = answers_among(reader, sample.hand, sample.other, BELGIUM)
        places, _ = align(answers, letters)
        found = cut_letters(sample.hand, word, [frames.mean() for frames in places])
        for letter, frames, answer, one in zip(word, places, letters, found):
            if letter in SAME_IN_BELGIUM and np.exp(answers[frames, answer].max()) >= 0.6:
                keep(abroad, letter, belgium.person((number, place)), one)
    for points, word, person in SpelledInLibras(signs, uece).words:
        hand, letters = points[:, RIGHT_HAND:], [LIBRAS.index(NUMBER_OF[letter]) for letter in word]
        answers = answers_among(reader, hand, other_hand(points), LIBRAS)
        louder = answers - 3 * (np.arange(len(LIBRAS)) == NONE)
        places, _ = align(louder, letters)
        found = cut_letters(hand, word, [frames.mean() for frames in places], MOVING)
        for letter, frames, answer, one in zip(word, places, letters, found):
            if np.exp(answers[frames, answer].max()) >= 0.35:
                keep(brazil, letter, person, one)
    for name, pool in (("cut-abroad", abroad), ("cut-libras", brazil)):
        save_letters(spelling / f"{name}.npz", pool)
        print(name, {letter: (len(people), sum(map(len, people.values()))) for letter, people in sorted(pool.items())})


# Export


def write_onnx(reader: LetterReader, words: list[str], version: str, path: Path) -> None:
    import onnx
    import onnxruntime as ort

    model = LetterReaderFile(reader).eval()
    path.parent.mkdir(parents=True, exist_ok=True)
    torch.onnx.export(model, (torch.zeros(1, 40, 162),), str(path), input_names=["frames"], output_names=["answers"],
                      dynamic_axes={"frames": {1: "time"}, "answers": {1: "time"}}, opset_version=17, dynamo=False)
    graph = onnx.load(path)
    settings = {
        "version": version, "letters": LETTERS, "digits": DIGITS, "quiet": QUIET, "gap": GAP, "fewest": FEWEST, "evidence": EVIDENCE,
        "number": NUMBER, "margin": MARGIN, "options": OPTIONS, "words": [{"letters": letters_of(word), "text": word} for word in words],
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


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    command = commands.add_parser("train")
    command.add_argument("reader", type=Path)
    command.add_argument("spelling", type=Path)
    command.add_argument("signs", type=Path)
    command.add_argument("avatar", type=Path)
    command.add_argument("uece", type=Path)
    command.add_argument("--epochs", type=int, default=16)
    command.add_argument("--seed", type=int, default=0)
    command.add_argument("--threads", type=int, default=2)
    command.add_argument("--leave-out", nargs="*", default=[])
    command.add_argument("--everything", action="store_true")
    command = commands.add_parser("cut")
    command.add_argument("reader", type=Path)
    command.add_argument("spelling", type=Path)
    command.add_argument("signs", type=Path)
    command.add_argument("uece", type=Path)
    command = commands.add_parser("export")
    command.add_argument("reader", type=Path)
    command.add_argument("output", type=Path)
    command.add_argument("--version", required=True)
    command = commands.add_parser("fixture")
    command.add_argument("folder", type=Path)
    args = parser.parse_args()
    if args.command == "train":
        torch.set_num_threads(args.threads)
        train({"spelling": args.spelling, "signs": SignFolder(args.signs), "avatar": args.avatar, "uece": args.uece,
               "words": WORDS, "left_out": args.leave_out, "everything": args.everything}, args.reader, args.epochs, args.seed)
    elif args.command == "cut":
        torch.set_num_threads(1)  # one recording at a time: more threads only wait for each other
        cut(restore(args.reader), args.spelling, SignFolder(args.signs), args.uece)
    elif args.command == "export":
        write_onnx(restore(args.reader), spelled_words(WORDS), args.version, args.output)
    else:
        write_fixture(args.folder)


if __name__ == "__main__":
    main()
