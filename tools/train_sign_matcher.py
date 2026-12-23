"""Train, test and export the network of sign_matcher.py.

    # Four parts of the signs and of the people, each left out of one run (one CPU core per run), with two seeds:
    python train_sign_matcher.py train run/a-0.pt CORPORA --avatar data/avatar.npz --fold 0 --seed 0
    python train_sign_matcher.py test CORPORA world.npz --avatar data/avatar.npz --runs run/a run/b
    # Which signs people and the avatar make the same way, judged by runs that never saw the sign:
    python train_sign_matcher.py compare same.json CORPORA world.npz --avatar data/avatar.npz --runs run/a run/b
    # The published file: two networks that learned from everything in CORPORA.
    python train_sign_matcher.py train run/a.pt CORPORA --avatar data/avatar.npz --seed 0
    python train_sign_matcher.py export ../models/libras-signs.onnx CORPORA world.npz --avatar data/avatar.npz \\
        --runs run/a.pt run/b.pt --same same.json --version 2026.12.5
    python train_sign_matcher.py fixture ../tests/SignBridge.Tests/Fixtures

CORPORA are the files of MINDS-Libras, Synae and SignEdu-LIBRAS made by extract_minds_landmarks.py and
extract_open_signs.py. Only recordings of one sign are used. world.npz (LIBRAS-EQT-UECE, extract_uece_landmarks.py) is
non-commercial, so the network does not learn from it: it is the test with cameras and people of another set, and its
signs become examples in the exported file. Leave it out of the export for a file without that restriction.
"""

from __future__ import annotations

import argparse
import json
import tempfile
import time
from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path
from typing import Iterable, Sequence

import numpy as np
import torch
from torch import nn

from libras_sequence import active_span
from libras_vocabulary import avatar_signs, label_glosses
from sign_matcher import AVATAR, MOMENTS, STORED, SignEncoder, SignMatcher, as_seen, embed, leading_hand_right, moments, vary

FOLDS = 4
TEXTS = Path(__file__).with_name("example_sign_texts.json")
OTHER_TEXTS = [Path(__file__).with_name(f"{name}.json") for name in ("sign_texts", "uece_sentence_texts")]
AVATAR_SIZE = 0.85  # its arms are longer, relative to the shoulders, than people's
SAME_MOVEMENT_RANK = 60  # of about 3,700 avatar signs: closer than this, the avatar's sign is the people's sign
ATTRIBUTION = (
    "Trained on MINDS-Libras, doi:10.5281/zenodo.2667329, CC BY 4.0; Synae, doi:10.5281/zenodo.20724652 and the other "
    "records of the series, CC BY 4.0; SignEdu-LIBRAS, doi:10.5281/zenodo.24954075, CC BY 4.0; and the VLibras avatar "
    "dictionary, LAViD-UFPB, GPL-3.0. Has examples of signs from LIBRAS-EQT-UECE, doi:10.5281/zenodo.21398895, "
    "CC BY-NC 4.0: non-commercial use only."
)
# When to suggest signs: see "Sugestões" in docs/ml/libras-sequence.md.
DEFAULTS = {"options": 4, "minSimilarity": 0.5, "shortest": 7, "longest": 60}


@dataclass(frozen=True)
class Examples:
    points: torch.Tensor  # (N, STORED, 54, 3), leading hand on the right
    signs: np.ndarray
    people: np.ndarray  # AVATAR for the movements of the avatar

    @property
    def avatar(self) -> torch.Tensor:
        return torch.from_numpy(self.people == AVATAR)


def texts() -> dict[str, list[str]]:
    return {k: v for file in (*OTHER_TEXTS, TEXTS) for k, v in json.loads(file.read_text(encoding="utf-8")).items()}


def _clips(path: Path, names: str, people: str | None) -> Iterable[tuple[np.ndarray, str, str]]:
    with np.load(path, allow_pickle=False) as data:
        frames, ends, labels = data["frames"], data["ends"], data[names].tolist()
        signers = data[people].tolist() if people else [AVATAR] * len(ends)
    for start, end, label, signer in zip(np.r_[0, ends[:-1]], ends, labels, signers, strict=True):
        yield frames[start:end], label, signer


def load(corpora: Sequence[Path], avatar: Path) -> Examples:
    known, clips = json.loads(TEXTS.read_text(encoding="utf-8")), []
    movements = set(avatar_signs().values())
    for frames, name, signer in _clips(avatar, "names", None):
        if name in movements:
            clips.append((frames * np.float32(AVATAR_SIZE), name, signer))
    for path in corpora:
        for frames, label, signer in _clips(path, "sentences", "signers"):
            glosses = (label,) if label in known else label_glosses(label)
            if len(glosses) == 1:
                clips.append((frames, glosses[0], signer))
    spans = [(active_span(frames), name, signer) for frames, name, signer in clips]
    spans = [span for span in spans if len(span[0]) >= 6]
    points = np.stack([moments(leading_hand_right(frames), STORED) for frames, _, _ in spans])
    return Examples(torch.from_numpy(points.reshape(-1, STORED, 54, 3).astype(np.float32)),
                    np.array([name for _, name, _ in spans]), np.array([signer for _, _, signer in spans]))


def person_fold(person: str) -> int | None:
    """People of the two sets with several of them take turns out of training. The others have one person."""
    return (int(person[-2:].strip("_ ")) - 1) % FOLDS if person.startswith(("MINDS", "INFORMANTE")) else None


def sign_folds(data: Examples) -> dict[str, int]:
    signs = sorted(set(data.signs[data.people != AVATAR]))
    return {signs[i]: place % FOLDS for place, i in enumerate(np.random.default_rng(5).permutation(len(signs)))}


def left_out_folds(data: Examples, runs: Sequence[str]) -> dict[str, int]:
    """The fold whose runs never saw each sign. It comes from the runs: a test corpus with more signs would draw others."""
    folds = {}
    for fold in range(FOLDS):
        left_out = [set(torch.load(f"{run}-{fold}.pt", weights_only=True)["left_out"]) for run in runs]
        if any(other != left_out[0] for other in left_out):
            raise ValueError("The runs left different signs out.")
        folds |= dict.fromkeys(left_out[0], fold)
    signs = sorted(set(data.signs[data.people != AVATAR]))
    never_seen = [sign for sign in signs if sign not in folds]
    folds |= {sign: place % FOLDS for place, sign in enumerate(never_seen)}
    return {sign: folds[sign] for sign in signs}


def train(data: Examples, steps: int, seed: int, fold: int | None = None, batch: int = 160,
          people_share: float = 0.45, **size: float) -> SignEncoder:
    """Two versions of a sign must be closer to each other than to any other sign of the batch.

    A pair is a person and the avatar, a person and another recording or person when there is one, and two variations
    of the avatar for the signs nobody recorded. With ``fold``, every recording of a quarter of the signs and of a
    quarter of the people stays out.
    """
    torch.manual_seed(seed)
    rng = np.random.default_rng(seed)
    folds = sign_folds(data)
    avatar = {data.signs[i]: i for i in np.flatnonzero(data.people == AVATAR)}
    takes: dict[str, dict[str, list[int]]] = defaultdict(lambda: defaultdict(list))
    for i in np.flatnonzero(data.people != AVATAR):
        if fold is None or (folds[data.signs[i]] != fold and person_fold(data.people[i]) != fold):
            takes[data.signs[i]][data.people[i]].append(i)
    several = {sign: sum(map(len, people.values())) > 1 for sign, people in takes.items()}
    recorded = np.array([sign for sign in takes if sign in avatar or several[sign]])
    everything = np.array(sorted(avatar))

    def take(sign: str, other_than: str | None = None) -> tuple[int, str]:
        people = [p for p in takes[sign] if p != other_than] or list(takes[sign])
        person = people[rng.integers(len(people))]
        return takes[sign][person][rng.integers(len(takes[sign][person]))], person

    encoder = SignEncoder(**size)
    optimizer = torch.optim.AdamW(encoder.parameters(), 2e-3, weight_decay=0.02)
    schedule = torch.optim.lr_scheduler.OneCycleLR(optimizer, 2e-3, total_steps=steps, pct_start=0.15)
    loss_of = nn.CrossEntropyLoss(label_smoothing=0.05)
    started = time.time()
    for step in range(steps):
        chosen = rng.choice(recorded, min(len(recorded), round(batch * people_share)), replace=False)
        first, second = [], []
        for sign in chosen:
            clip, person = take(sign)
            first.append(clip)
            use_avatar = sign in avatar and (rng.random() < 0.6 or not several[sign])
            second.append(avatar[sign] if use_avatar else take(sign, person)[0])
        rest = [avatar[s] for s in rng.choice(np.setdiff1d(everything, chosen), batch - len(chosen), replace=False)]
        index = torch.tensor(first + rest + second + rest)
        a, b = encoder(vary(data.points[index], data.avatar[index])).split(batch)
        scores = a @ b.T * 14
        loss = (loss_of(scores, torch.arange(batch)) + loss_of(scores.T, torch.arange(batch))) / 2
        optimizer.zero_grad()
        loss.backward()
        nn.utils.clip_grad_norm_(encoder.parameters(), 1.0)
        optimizer.step()
        schedule.step()
        if step % 250 == 0 or step == steps - 1:
            print(f"step {step} loss {loss.item():.3f} {time.time() - started:.0f} s", flush=True)
    return encoder.eval()


def restore(path: Path) -> SignEncoder:
    saved = torch.load(path, weights_only=True)
    encoder = SignEncoder(**saved["size"])
    encoder.load_state_dict(saved["state"])
    return encoder.eval()


@torch.no_grad()
def directions(encoders: Sequence[nn.Module], data: Examples, index: Sequence[int], variations: int = 0) -> torch.Tensor:
    """One direction per clip, averaged over light variations: an example should not depend on small details."""
    torch.manual_seed(1)
    points, avatar = data.points[index], data.avatar[index]
    total = embed(encoders, as_seen(points, avatar))
    for _ in range(variations):
        total = total + embed(encoders, vary(points, avatar, 0.6))
    # Every encoder keeps the same weight.
    parts = nn.functional.normalize(total.reshape(len(points), len(encoders), -1), dim=-1)
    return parts.flatten(1) / len(encoders) ** 0.5


def compare(data: Examples, runs: Sequence[str]) -> dict[str, bool]:
    """Do people and the avatar make the same movement? Place of the avatar's sign among all of them, per sign."""
    folds, same = left_out_folds(data, runs), {}
    avatar = np.flatnonzero(data.people == AVATAR)
    column = {data.signs[i]: c for c, i in enumerate(avatar)}
    for fold in range(FOLDS):
        encoders = [restore(Path(f"{run}-{fold}.pt")) for run in runs]
        examples = directions(encoders, data, avatar, 2)
        for sign in (s for s, f in folds.items() if f == fold and s in column):
            clips = np.flatnonzero((data.signs == sign) & (data.people != AVATAR))
            scores = directions(encoders, data, clips) @ examples.T
            places = (scores > scores[:, column[sign], None]).sum(1)
            same[sign] = bool(places.float().median() < SAME_MOVEMENT_RANK)
    return dict(sorted(same.items()))


def evaluate(data: Examples, runs: Sequence[str], draws: int = 8) -> list[tuple[str, str, int, float, float]]:
    """Signs and people the network never saw, with one example by another person, among all recorded signs.

    The avatar is a second example of the signs where that one person moves like it. Each result has the corpus, the
    sign, how many others came before it, the best similarity, and the best one if the sign were not in the list.
    """
    folds, rng = left_out_folds(data, runs), np.random.default_rng(3)
    signs = sorted(folds)
    column = {sign: c for c, sign in enumerate(signs)}
    people = np.flatnonzero(data.people != AVATAR)
    owner = np.array([column[data.signs[i]] for i in people])
    avatar = np.flatnonzero(data.people == AVATAR)
    place = {data.signs[i]: c for c, i in enumerate(avatar)}
    has_avatar = np.array([sign in place for sign in signs])
    own = np.array([place.get(sign, 0) for sign in signs])
    found = []
    for fold in range(FOLDS):
        encoders = [restore(Path(f"{run}-{fold}.pt")) for run in runs]
        clips = directions(encoders, data, people, 2)
        plain = directions(encoders, data, people)
        movements = directions(encoders, data, avatar, 2)
        source = np.array([data.people[i].split()[0].split("_")[0] for i in people])
        left_out = np.array([folds[data.signs[i]] == fold for i in people])
        unseen = np.array([person_fold(data.people[i]) == fold for i in people])
        tested = np.flatnonzero(left_out & (unseen | (source == "SIGNEDU")))
        for _ in range(draws):
            chosen = []
            for c in range(len(signs)):
                options = np.flatnonzero((owner == c) & ~unseen & (source != "SIGNEDU"))
                chosen.append(rng.choice(options) if len(options) else -1)
            chosen = np.array(chosen)
            person = clips[chosen] * torch.from_numpy(chosen >= 0)[:, None]
            closeness = person @ movements.T
            rank = (closeness > closeness[np.arange(len(signs)), own][:, None]).sum(1).numpy()
            same = has_avatar & (chosen >= 0) & (rank < SAME_MOVEMENT_RANK)
            movement = movements[own] * torch.from_numpy(same)[:, None]
            scores = torch.maximum(plain[tested] @ person.T, plain[tested] @ movement.T).numpy()
            for row, clip in zip(scores, tested):
                right = owner[clip]
                if chosen[right] < 0:
                    continue
                others = np.delete(row, right)
                found.append((source[clip], signs[right], int((others > row[right]).sum()), row.max(), others.max()))
    return found


def report(found: list[tuple]) -> None:
    by_source = defaultdict(lambda: defaultdict(list))
    for source, sign, place, _, _ in found:
        by_source[source][sign].append(place)
    for source, by_sign in by_source.items():
        shares = [np.mean([np.mean(np.array(p) < k) for p in by_sign.values()]) for k in (1, 3, 4, 5)]
        print(f"{source:11s} {len(by_sign):3d} signs  first {shares[0]:.0%}  in 3 {shares[1]:.0%}  "
              f"in 4 {shares[2]:.0%}  in 5 {shares[3]:.0%}")
    weight = {(s, g): 1 / len(p) for s, signs in by_source.items() for g, p in signs.items()}
    w = np.array([weight[s, g] for s, g, *_ in found])
    place, best, absent = (np.array([f[i] for f in found]) for i in (2, 3, 4))
    print("limit  shown  right in 4 (of shown)  right in 4 (of all)  shown when the sign is not in the list")
    for limit in np.arange(0.3, 0.75, 0.05):
        shown = best >= limit
        right = shown & (place < 4)
        print(f"{limit:.2f}   {w @ shown / w.sum():.0%}    {w @ right / max(w @ shown, 1e-9):.0%}    "
              f"{w @ right / w.sum():.0%}    {w @ (absent >= limit) / w.sum():.0%}")


def build(data: Examples, encoders: Sequence[SignEncoder], same: dict[str, bool]) -> tuple[SignMatcher, list[str]]:
    """The matcher with one example per person and sign, plus the avatar where it makes the same movement."""
    people = data.people != AVATAR
    signs = sorted(set(data.signs[people]))
    examples = []
    for sign in signs:
        rows = []
        for person in sorted(set(data.people[people & (data.signs == sign)])):
            takes = np.flatnonzero((data.signs == sign) & (data.people == person))
            mean = directions(encoders, data, takes, 2).mean(0, keepdim=True)
            rows.append(nn.functional.normalize(mean, dim=-1))
        if same.get(sign, False):
            rows.append(directions(encoders, data, np.flatnonzero((data.signs == sign) & ~people), 4))
        examples.append(torch.cat(rows))
    return SignMatcher(encoders, examples).eval(), signs


def write_onnx(matcher: SignMatcher, metadata: dict, path: Path) -> float:
    import onnx
    import onnxruntime as ort

    path.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory() as folder:
        raw = Path(folder) / "raw.onnx"
        torch.onnx.export(matcher, (torch.zeros(1, MOMENTS, 162),), str(raw), input_names=["frames"],
                          output_names=["similarity"], opset_version=17, dynamo=False)
        graph = onnx.load(raw)
    onnx.helper.set_model_props(graph, {"signbridge": json.dumps(metadata, ensure_ascii=False)})
    onnx.checker.check_model(graph)
    onnx.save(graph, path)
    session = ort.InferenceSession(str(path), providers=["CPUExecutionProvider"])
    rng, worst = np.random.default_rng(0), 0.0
    for lost in (None, slice(36, 99), slice(99, 162)):
        frames = rng.normal(0, 0.5, (1, MOMENTS, 162)).astype(np.float32)
        if lost:
            frames[:, 5:20, lost] = 0
        with torch.no_grad():
            expected = matcher(torch.from_numpy(frames)).numpy()
        worst = max(worst, float(np.abs(session.run(None, {"frames": frames})[0] - expected).max()))
    if worst > 1e-3:
        raise RuntimeError(f"ONNX output differs from PyTorch by {worst}.")
    return worst


def metadata_for(signs: Sequence[str], names: dict[str, Sequence[str]], version: str, **settings) -> dict:
    if missing := [sign for sign in signs if sign not in names]:
        raise ValueError(f"Write the Portuguese and English text of these signs in {TEXTS.name}: {missing}")
    entries = [{"gloss": sign, "pt": names[sign][0].rstrip("."), "en": names[sign][1].rstrip(".")} for sign in signs]
    return {"version": version, "moments": MOMENTS, **DEFAULTS, **settings, "signs": entries}


def write_fixture(folder: Path) -> None:
    """An untrained network with invented examples: the .NET test only needs the same input to give the same answer."""
    import onnxruntime as ort

    torch.manual_seed(5)
    rng = np.random.default_rng(5)
    encoders = [SignEncoder(width=16, size=8, layers=1).eval() for _ in range(2)]

    def movement(kind: int) -> np.ndarray:
        steps = np.linspace(0, 1, 26)[:, None]
        frames = np.zeros((26, 162), np.float32)
        frames[:, 0], frames[:, 3], frames[:, 7], frames[:, 10] = 0.5, -0.5, -0.7, -0.7
        target = np.array([(-0.2, 0.6, 0.4), (0.7, 0.1, 0.3), (-0.9, 0.3, 0.6)][kind])
        frames[:, 15:18] = np.array([-0.6, -0.2, 0.2]) + (target + 0.6) * np.sin(np.pi * steps) * 0.6
        finger = np.stack([np.linspace(0, 0.4, 21), np.linspace(0, 0.3 + 0.2 * kind, 21), np.sin(np.arange(21) + kind) * 0.1], 1)
        frames[:, 99:162] = (frames[:, None, 15:18] + finger).reshape(26, -1)
        return np.round(frames + rng.normal(0, 0.003, frames.shape) * (frames != 0), 3).astype(np.float32)

    clips = [movement(kind) for kind in range(3)]
    with torch.no_grad():
        examples = [embed(encoders, torch.from_numpy(moments(c)).reshape(1, MOMENTS, 54, 3)) for c in clips]
    matcher = SignMatcher(encoders, [torch.cat([examples[0], examples[0].roll(1, 1)]), *examples[1:]]).eval()
    names = {"UM": ("Um", "One"), "DOIS": ("Dois", "Two"), "TRES": ("Três", "Three")}
    path = folder / "tiny-libras-signs.onnx"
    write_onnx(matcher, metadata_for(list(names), names, "fixture", options=2, minSimilarity=0.5), path)
    session = ort.InferenceSession(str(path), providers=["CPUExecutionProvider"])
    signed = movement(1)
    columns = np.flatnonzero(signed.any(axis=0))
    similarity = session.run(None, {"frames": moments(leading_hand_right(signed))[None]})[0][0]
    (folder / "tiny-libras-signs.json").write_text(json.dumps({
        "columns": columns.tolist(), "frames": [[round(float(v), 3) for v in row] for row in signed[:, columns]],
        "expected": [round(float(v), 5) for v in similarity],
    }) + "\n", encoding="utf-8")
    print("similarity", similarity)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    for name in ("train", "compare", "test", "export"):
        command = commands.add_parser(name)
        if name != "test":
            command.add_argument("output", type=Path)
        command.add_argument("corpora", type=Path, nargs="+")
        command.add_argument("--avatar", type=Path, required=True)
        if name == "train":
            command.add_argument("--fold", type=int, choices=range(FOLDS))
            command.add_argument("--steps", type=int, default=1500)
            command.add_argument("--seed", type=int, default=0)
        else:
            command.add_argument("--runs", nargs="+", required=True, help="Checkpoints; without -FOLD.pt, except in export.")
        if name == "export":
            command.add_argument("--same", type=Path, required=True, help="File written by the compare command.")
            command.add_argument("--version", default="dev")
    commands.add_parser("fixture").add_argument("folder", type=Path)
    args = parser.parse_args()
    if args.command == "fixture":
        write_fixture(args.folder)
        return
    data = load(args.corpora, args.avatar)
    if args.command == "train":
        torch.set_num_threads(1)
        encoder = train(data, args.steps, args.seed, args.fold)
        args.output.parent.mkdir(parents=True, exist_ok=True)
        left_out = [str(sign) for sign, fold in sign_folds(data).items() if fold == args.fold]
        torch.save({"state": encoder.state_dict(), "size": {}, "left_out": left_out}, args.output)
    elif args.command == "compare":
        same = compare(data, args.runs)
        args.output.write_text(json.dumps(same, ensure_ascii=False, indent=0) + "\n", encoding="utf-8")
        print(f"{sum(same.values())} of {len(same)} signs are made the same way")
    elif args.command == "test":
        report(evaluate(data, args.runs))
    else:
        same, names = json.loads(args.same.read_text(encoding="utf-8")), texts()
        matcher, signs = build(data, [restore(Path(run)) for run in args.runs], same)
        worst = write_onnx(matcher, metadata_for(signs, names, args.version, attribution=ATTRIBUTION), args.output)
        print(f"{len(signs)} signs, {len(matcher.examples)} examples, ONNX differs by {worst:.1e}")


if __name__ == "__main__":
    main()
