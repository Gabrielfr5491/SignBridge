"""Train and export the network of sign_matcher.py. ``evaluate_sign_matcher.py`` tests it.

    # Two halves of the signs and of the people, each left out of one run (one CPU core per run), to be tested:
    python train_sign_matcher.py train run/first-0.pt signs_folder --fold 0
    python train_sign_matcher.py train run/first-1.pt signs_folder --fold 1
    # Which recordings under one name are the same movement, and which signs look alike, judged by those runs:
    python train_sign_matcher.py look alike.json signs_folder --runs run/first-0.pt run/first-1.pt
    python train_sign_matcher.py train run/a-0.pt signs_folder --alike alike.json --fold 0
    # The published file: two networks that learned from everything.
    python train_sign_matcher.py train run/a.pt signs_folder --alike alike.json --seed 0
    python train_sign_matcher.py train run/b.pt signs_folder --alike alike.json --seed 1
    python train_sign_matcher.py export ../models/libras-signs.onnx signs_folder --runs run/a.pt run/b.pt --version 2026.12.6
    python train_sign_matcher.py fixture ../tests/SignBridge.Tests/Fixtures

signs_folder is made by sign_clips.py. The list of signs is every movement of the 3D avatar, every sign of the Libras
Signbank and every sign of the recordings of people. The signs of other countries only teach how two people make one sign.
"""

from __future__ import annotations

import argparse
import json
import tempfile
import time
import zlib
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from pathlib import Path
from typing import Iterable, Sequence

import numpy as np
import torch
import torch.nn.functional as F
from torch import nn

from libras_vocabulary import TEXTS, names_of_signs, one_name
from sign_clips import SignClips
from sign_matcher import HAND_POINTS, MOMENTS, SIDES, SignEncoder, SignMatcher, _lowered, as_seen, embed, vary

FOLDS = 2
LISTED = ("avatar", "signbank")  # one recording of each sign: they are the list
COPIED = ("minds", "signedu", "world")  # everyone in the set repeats the same movement
OPEN = ("synae", *COPIED)  # open sets of people signing Libras
IN_SENTENCES = "sentences"  # signs that cut_sentence_signs.py found in whole sentences
RECORDED = (*OPEN, "contributed", IN_SENTENCES)  # and what people recorded on the site
FOREIGN, WEBCAMS = "lsfb", ("bim", "usl", "swl")  # other sign languages
SEVERAL_PEOPLE = ("MINDS", "INFORMANTE")
SHARES = {"foreign": 0.3, "webcams": 0.2, "libras": 0.3}  # of a batch; the rest is the list against itself
SAME_MOVEMENT = 0.04  # a recording is among this share of the list closest to another one
VARIATIONS = 8  # of each example, which is mostly a single recording
ATTRIBUTION = (
    "Trained on, and with examples from: Libras Signbank, Quadros, R., versao 2.0, 2023, UFSC, CC BY-NC-SA 4.0; the "
    "VLibras avatar dictionary, LAViD-UFPB, GPL-3.0; MINDS-Libras, doi:10.5281/zenodo.2667329, CC BY 4.0; Synae, "
    "doi:10.5281/zenodo.20724652 and the other records of the series, CC BY 4.0; SignEdu-LIBRAS, "
    "doi:10.5281/zenodo.24954075, CC BY 4.0; LIBRAS-EQT-UECE, doi:10.5281/zenodo.21398895, CC BY-NC 4.0. Also trained "
    "on LSFB, Fink et al. 2021, University of Namur, CC BY-NC-SA 4.0; SWL-LSE, doi:10.5281/zenodo.13691887, CC BY 4.0; "
    "BIM-SIGN Pose, doi:10.5281/zenodo.21631884, CC BY-NC 4.0; USL, doi:10.5281/zenodo.24916763, CC BY 4.0. "
    "Non-commercial use only."
)


def fold_of_sign(sign: str) -> int:
    return zlib.crc32(one_name(sign).encode()) % FOLDS


def fold_of_person(person: str) -> int | None:
    """People of the sets with several of them take turns out of the training. The other sets have one person each."""
    return int(person[-2:].strip("_ ")) % FOLDS if person.startswith(SEVERAL_PEOPLE) else None


def fold_of_sentence(text: str) -> int | None:
    return zlib.crc32(text.encode()) % FOLDS if text else None


def left_out(clips: SignClips, fold: int) -> np.ndarray:
    """Every recording of half of the signs, every one of half of the people and what was cut out of half of the sentences."""
    folds = zip(map(fold_of_sign, clips.signs), map(fold_of_person, clips.people), map(fold_of_sentence, clips.texts))
    return np.isin(clips.sources, RECORDED) & np.array([fold in own for own in folds])


@dataclass
class Batches:
    """Pairs of recordings of the same sign. The network has to tell each pair from all the others of the batch."""

    clips: SignClips
    fold: int | None
    alike: dict
    rng: np.random.Generator
    size: int = 200
    listed: dict[str, list[int]] = field(init=False)
    libras: list[tuple[str, list[list[int]]]] = field(init=False)  # name and recordings per person
    abroad: dict[str, dict[str, list[list[int]]]] = field(init=False)

    def __post_init__(self) -> None:
        clips = self.clips
        out = left_out(clips, self.fold) if self.fold is not None else np.zeros(len(clips.signs), bool)
        self.listed = defaultdict(list)
        for i in np.flatnonzero(np.isin(clips.sources, LISTED)):
            self.listed[clips.signs[i]].append(i)
        self.libras = []
        for movement in self.alike.get("same", []) or self._same_name():
            people = defaultdict(list)
            for i in movement:
                if not out[i]:  # two recordings of the Signbank with one name count as two people
                    people[f"{i}" if clips.sources[i] == "signbank" else clips.people[i]].append(i)
            if len(people) > 1:
                self.libras.append((clips.signs[movement[0]], list(people.values())))
        self.of_name = defaultdict(list)
        for number, (sign, _) in enumerate(self.libras):
            self.of_name[sign].append(number)
        self.abroad = {}
        for kind, sources in (("foreign", (FOREIGN,)), ("webcams", WEBCAMS)):
            found = defaultdict(lambda: defaultdict(list))
            for i in np.flatnonzero(np.isin(clips.sources, sources)):
                found[clips.signs[i]][clips.people[i]].append(i)
            self.abroad[kind] = {sign: list(people.values()) for sign, people in found.items() if len(people) > 1}
        self.names = sorted({one_name(s) for s in self.listed} | {one_name(s) for s, _ in self.libras}
                            | {s for signs in self.abroad.values() for s in signs})

    def _same_name(self) -> list[list[int]]:
        """Before any network can say which movements are the same."""
        movements = defaultdict(list)
        for i in np.flatnonzero(np.isin(self.clips.sources, COPIED)):
            movements[self.clips.signs[i], self.clips.sources[i]].append(i)
        return list(movements.values())

    def _pair(self, people: list[list[int]]) -> tuple[int, int]:
        first, second = self.rng.choice(len(people), 2, replace=False)
        return self.rng.choice(people[first]), self.rng.choice(people[second])

    def next(self) -> list[tuple[int, int]]:
        rng, pairs, used = self.rng, [], set()
        share = {kind: round(self.size * SHARES[kind]) if self.abroad[kind] else 0 for kind in self.abroad}
        room = self.size - sum(share.values())

        def libras(number: int) -> None:
            sign, people = self.libras[number]
            if one_name(sign) not in used:
                used.add(one_name(sign))
                pairs.append(self._pair(people))

        def itself(sign: str) -> None:
            if one_name(sign) not in used:
                used.add(one_name(sign))
                pairs.append((clip := rng.choice(self.listed[sign]), clip))

        look_alikes = self.alike.get("signs", {})
        seeds = list(look_alikes)
        while seeds and len(pairs) < room / 2:  # a sign together with those it is mistaken for
            sign = seeds[rng.integers(len(seeds))]
            for other in (sign, *rng.permutation(look_alikes[sign])[:7]):
                if self.of_name.get(other) and rng.random() < 0.7:
                    libras(rng.choice(self.of_name[other]))
                elif other in self.listed:
                    itself(other)
        for number in rng.permutation(len(self.libras))[: round(self.size * SHARES["libras"])]:
            if len(pairs) < room:
                libras(number)
        signs = list(self.listed)
        while len(pairs) < room:
            itself(signs[rng.integers(len(signs))])
        pairs = pairs[:room]
        for kind, count in share.items():
            signs = list(self.abroad[kind].values())
            pairs += [self._pair(signs[i]) for i in rng.choice(len(signs), min(count, len(signs)), replace=False)]
        return pairs


def arrive_and_leave(points: torch.Tensor, size: float = 0.2) -> torch.Tensor:
    """In a conversation the hands come from the previous sign and leave for the next one."""
    batch, steps = points.shape[:2]
    points, moment = points.clone(), torch.arange(steps) / (steps - 1)
    for wrist, elbow, first in SIDES:
        reach = 0.08 + torch.rand(batch, 2) * 0.22
        push = torch.randn(batch, 2, 3) * size * (torch.rand(batch, 2, 1) < 0.6)
        near = torch.stack([1 - moment / reach[:, :1], 1 - (1 - moment) / reach[:, 1:]], 1).clamp_min(0) ** 2
        move = (near[:, :, :, None] * push[:, :, None]).sum(1)
        hand = points[:, :, first : first + HAND_POINTS]
        hand += move[:, :, None] * (hand.abs().sum((2, 3)) > 0)[:, :, None, None]
        points[:, :, wrist] += move
        points[:, :, elbow] += 0.4 * move
    return points


def lose_resting_hands(points: torch.Tensor, which: torch.Tensor) -> torch.Tensor:
    points = points.clone()
    for wrist, elbow, first in SIDES:
        points[:, :, first : first + HAND_POINTS] *= ~(which[:, None] & _lowered(points, wrist, elbow))[:, :, None, None]
    return points


def train(clips: SignClips, steps: int, seed: int = 0, fold: int | None = None, alike: dict | None = None,
          batch: int = 200, **size: int) -> SignEncoder:
    """Two recordings of a sign must be closer to each other than to any other sign of the batch, and each one close to
    a direction learned for its name and away from those of all the other names."""
    torch.manual_seed(seed)
    batches = Batches(clips, fold, alike or {}, np.random.default_rng(seed), batch)
    column = {name: i for i, name in enumerate(batches.names)}
    names = torch.tensor([column.get(one_name(sign) if source in LISTED + RECORDED else sign, -1)
                          for sign, source in zip(clips.signs, clips.sources)])
    avatar, foreign = torch.from_numpy(clips.sources == "avatar"), torch.from_numpy(clips.sources == FOREIGN)
    encoder = SignEncoder(**size)
    learned = nn.Parameter(torch.randn(len(column), encoder.leave.out_features) * 0.05)
    optimizer = torch.optim.AdamW([{"params": encoder.parameters(), "weight_decay": 0.02},
                                   {"params": [learned], "weight_decay": 0.0}], 2e-3)
    schedule = torch.optim.lr_scheduler.OneCycleLR(optimizer, 2e-3, total_steps=steps, pct_start=0.15)
    loss_of, started = nn.CrossEntropyLoss(label_smoothing=0.05), time.time()

    def both_ways(scores: torch.Tensor) -> torch.Tensor:
        right = torch.arange(len(scores))
        return (loss_of(scores, right) + loss_of(scores.T, right)) / 2

    for step in range(steps):
        index = np.array(batches.next()).T.reshape(-1)
        points = clips.anywhere(index, batches.rng)
        points = lose_resting_hands(points, foreign[index] & (torch.rand(len(index)) < 0.7))
        whole, parts = encoder.train().whole_and_parts(arrive_and_leave(vary(points, avatar[index])))
        (a, b), (c, d) = whole.chunk(2), parts.flatten(1).chunk(2)
        by_whole, by_parts = a @ b.T * 14, c @ d.T * 14 / encoder.parts
        loss = (both_ways(by_whole) + both_ways(by_parts) + both_ways(by_whole + by_parts)) / 2
        right = F.one_hot(names[index], len(column))
        loss = loss + 0.5 * loss_of((whole @ F.normalize(learned, dim=-1).T - 0.15 * right) * 24, names[index])
        optimizer.zero_grad()
        loss.backward()
        nn.utils.clip_grad_norm_(encoder.parameters(), 1.0)
        optimizer.step()
        schedule.step()
        if step % 250 == 0 or step == steps - 1:
            print(f"step {step} loss {loss.item():.3f} {time.time() - started:.0f} s", flush=True)
    return encoder.eval()


def save(encoder: SignEncoder, path: Path, fold: int | None) -> None:
    size = {"width": encoder.leave_part.in_features, "size": encoder.leave.out_features, "layers": len(encoder.norms),
            "parts": encoder.parts, "part_size": encoder.leave_part.out_features}
    path.parent.mkdir(parents=True, exist_ok=True)
    torch.save({"state": encoder.state_dict(), "size": size, "fold": -1 if fold is None else fold}, path)


def restore(path: Path) -> SignEncoder:
    saved = torch.load(path, weights_only=True)
    encoder = SignEncoder(**saved["size"])
    encoder.load_state_dict(saved["state"])
    return encoder.eval()


def _one_direction(found: torch.Tensor, encoders: int) -> torch.Tensor:
    """Length 1, with the same weight for every encoder."""
    each = F.normalize(found.reshape(len(found), encoders, -1), dim=-1)
    return each.flatten(1) / encoders**0.5


@torch.no_grad()
def directions(encoders: Sequence[nn.Module], clips: SignClips, index: np.ndarray, batch: int = 512) -> torch.Tensor:
    """One direction per recording, in the middle of those of the sign alone and with the hands' way there and back."""
    found, always_visible = [], torch.from_numpy(clips.always_visible)
    for part in np.array_split(np.asarray(index, int), max(1, -(-len(index) // batch))):
        total = sum(embed(encoders, as_seen(points, always_visible[part])) for points in (clips.tight(part), clips.whole(part)))
        found.append(_one_direction(total, len(encoders)))
    result = torch.cat(found)
    if not torch.isfinite(result).all():
        raise RuntimeError("A recording has no direction.")
    return result


@torch.no_grad()
def example_directions(encoders: Sequence[nn.Module], clips: SignClips, index: np.ndarray, batch: int = 512) -> torch.Tensor:
    """In the middle of the recording and of how other people would make the same movement in front of other cameras."""
    total, rng = directions(encoders, clips, index, batch), np.random.default_rng(0)
    always_visible = torch.from_numpy(clips.always_visible)
    with torch.random.fork_rng():
        torch.manual_seed(0)
        for _ in range(VARIATIONS):
            total += torch.cat([
                _one_direction(embed(encoders, vary(clips.anywhere(part, rng), always_visible[part])), len(encoders))
                for part in np.array_split(np.asarray(index, int), max(1, -(-len(index) // batch)))
            ]) / VARIATIONS
    return _one_direction(total, len(encoders))


def look(clips: SignClips, encoders: Sequence[nn.Module], neighbours: int = 20) -> dict:
    """What later runs need: recordings under one name that are the same movement, and signs that look like each other.

    Two recordings are the same movement when each one is among the closest to the other. In the sets where everyone
    copied one movement, they always are.
    """
    libras = np.flatnonzero(np.isin(clips.sources, LISTED + RECORDED))
    where = directions(encoders, clips, libras)
    listed = np.flatnonzero(np.isin(clips.sources[libras], LISTED))
    by_name, same = defaultdict(list), []
    for row, i in enumerate(libras):
        by_name[clips.signs[i]].append(row)
    for rows in by_name.values():
        everyone = np.sort((where[rows] @ where[listed].T).numpy(), 1)
        between = (where[rows] @ where[rows].T).numpy()
        closer = np.array([[1 - np.searchsorted(everyone[a], between[a, b]) / len(listed) for b in range(len(rows))]
                           for a in range(len(rows))])
        source = clips.sources[libras[rows]]
        copied = np.isin(source, COPIED)
        linked = (np.maximum(closer, closer.T) < SAME_MOVEMENT) | (copied[:, None] & (source[:, None] == source[None]))
        left = set(range(len(rows)))
        while left:  # from the best connected recording
            seed = max(left, key=lambda a: sum(linked[a, b] for b in left))
            group = [b for b in sorted(left) if linked[seed, b] or b == seed]
            left -= set(group)
            if len(group) > 1:
                same.append([int(libras[rows[b]]) for b in group])
    names = sorted({one_name(clips.signs[libras[row]]) for row in listed})
    column = {name: i for i, name in enumerate(names)}
    owner = np.array([column[one_name(clips.signs[libras[row]])] for row in listed])
    closeness = np.full((len(names), len(names)), -1.0, np.float32)
    for row, own in zip((where[listed] @ where[listed].T).numpy(), owner):
        best = np.full(len(names), -1.0, np.float32)
        np.maximum.at(best, owner, row)
        closeness[own] = np.maximum(closeness[own], best)
    np.fill_diagonal(closeness, -1)
    order = np.argsort(-closeness, 1)[:, : min(neighbours, len(names) - 1)]
    return {"same": same, "signs": {name: [names[j] for j in order[i]] for i, name in enumerate(names)}}


@dataclass(frozen=True)
class Examples:
    """The list of signs. The avatar and the Signbank show each movement once. A person is one example of each sign that
    they recorded, and another one if they also made it in sentences, where it is faster and comes from another sign."""

    names: list[str]
    sign: np.ndarray  # of each example, its place in ``names``
    directions: torch.Tensor
    person: np.ndarray  # empty for the avatar and the Signbank
    in_sentences: np.ndarray

    def people(self) -> Counter:
        """How many were recorded making each sign by itself. Who only made it in a sentence does not count: what is cut
        out of a sentence and looks like such a sign is too often another one to go into the message without asking."""
        alone = ~self.in_sentences & (self.person != "")
        return Counter(self.names[sign] for sign, _ in set(zip(self.sign[alone], self.person[alone])))


def examples_of(clips: SignClips, encoders: Sequence[nn.Module]) -> Examples:
    """A sign with an empty text in ``sign_names.tsv``, such as a swear word, is never offered. One that is not there still
    needs a text, unless it only came along inside a sentence."""
    texts = names_of_signs()
    offered = [all(texts.get(one_name(sign), ("",) if source == IN_SENTENCES else ("not written yet",)))
               for sign, source in zip(clips.signs, clips.sources)]
    index = np.flatnonzero(np.isin(clips.sources, LISTED + RECORDED) & offered)
    where = example_directions(encoders, clips, index)
    rows = defaultdict(list)
    for row, i in enumerate(index):
        who = (i, "") if clips.sources[i] in LISTED else (-1, clips.people[i])
        rows[one_name(clips.signs[i]), *who, clips.sources[i] == IN_SENTENCES].append(row)
    names = sorted({name for name, *_ in rows})
    column = {name: i for i, name in enumerate(names)}
    signs, _, people, in_sentences = zip(*rows)
    return Examples(names, np.array([column[sign] for sign in signs]),
                    F.normalize(torch.stack([where[own].mean(0) for own in rows.values()]), dim=-1),
                    np.array(people), np.array(in_sentences))


def metadata_for(signs: Sequence[str], texts: dict[str, tuple[str, str]], version: str, people: dict[str, int] | None = None,
                 **settings) -> dict:
    """``people``: how many were recorded making each sign. Without it, only the avatar or the Signbank showed the sign."""
    if missing := [sign for sign in signs if sign not in texts]:
        raise ValueError(f"Write the Portuguese and English text of these signs in {TEXTS.name}: {missing}")
    entries = [{"gloss": sign, "pt": texts[sign][0], "en": texts[sign][1]} for sign in signs]
    for entry in entries:
        if people and people.get(entry["gloss"]):
            entry["people"] = people[entry["gloss"]]
    return {"version": version, "moments": MOMENTS, **settings, "signs": entries, "attribution": ATTRIBUTION}


def matcher_of(encoders: Sequence[SignEncoder], owner: np.ndarray, examples: torch.Tensor) -> SignMatcher:
    return SignMatcher(encoders, [examples[owner == sign] for sign in range(owner.max() + 1)]).eval()


def write_onnx(matcher: SignMatcher, metadata: dict, path: Path) -> None:
    import onnx
    import onnxruntime as ort

    path.parent.mkdir(parents=True, exist_ok=True)
    outputs = ["similarity", "direction"]
    with tempfile.TemporaryDirectory() as folder:
        raw = Path(folder) / "raw.onnx"
        # Folding constants would write the examples as decimals, four times larger. The server folds them when it starts.
        torch.onnx.export(matcher, (torch.zeros(2, MOMENTS, 162),), str(raw), input_names=["frames"], output_names=outputs,
                          dynamic_axes={name: {0: "takes"} for name in ("frames", *outputs)}, opset_version=17, dynamo=False,
                          do_constant_folding=False)
        graph = onnx.load(raw)
    onnx.helper.set_model_props(graph, {"signbridge": json.dumps(metadata, ensure_ascii=False)})
    onnx.checker.check_model(graph)
    onnx.save(graph, path)
    session = ort.InferenceSession(str(path), providers=["CPUExecutionProvider"])
    rng = np.random.default_rng(0)
    for takes, lost in ((1, None), (3, slice(36, 99)), (2, slice(99, 162))):
        frames = rng.normal(0, 0.5, (takes, MOMENTS, 162)).astype(np.float32)
        if lost:
            frames[:, 5:20, lost] = 0
        with torch.no_grad():
            expected = matcher(torch.from_numpy(frames))
        for name, ours, theirs in zip(outputs, expected, session.run(outputs, {"frames": frames})):
            if (worst := float(np.abs(theirs - ours.numpy()).max())) > 1e-3:
                raise RuntimeError(f"ONNX {name} differs from PyTorch by {worst}.")


def write_fixture(folder: Path) -> None:
    """A small untrained network with three invented signs and what it answers, to check that the server prepares its
    input the same way."""
    rng = np.random.default_rng(4)
    torch.manual_seed(4)
    encoder = SignEncoder(width=16, size=8, layers=1, parts=2, part_size=4).eval()

    def take(kind: float, noise: float) -> np.ndarray:
        path = np.sin(np.linspace(0, np.pi, 30))[:, None]
        frames = np.zeros((30, 162), np.float32)
        frames[:, 0], frames[:, 3], frames[:, 7], frames[:, 10] = 0.5, -0.5, -0.7, -0.7
        frames[:, 15:18] = np.array([-0.6, -0.5, 0.2]) + path * [np.cos(kind), 1.0, np.sin(kind)]
        fingers = np.stack([np.linspace(0, 0.4, 21), np.linspace(0, 0.1 * kind, 21), np.sin(np.arange(21) * kind) * 0.1], 1)
        frames[:, 99:162] = (frames[:, None, 15:18] + fingers).reshape(30, -1)
        return frames + (rng.normal(0, noise, frames.shape) * (frames != 0)).astype(np.float32)

    def seen(frames: np.ndarray) -> torch.Tensor:
        places = np.linspace(0, len(frames) - 1, MOMENTS).round().astype(int)
        return torch.from_numpy(frames[places]).view(1, MOMENTS, 54, 3)

    with torch.no_grad():
        matcher = SignMatcher([encoder], [encoder(seen(take(kind, 0))) for kind in (0.5, 1.5, 2.5)]).eval()
        example = take(1.5, 0.003).round(4)
        similarity, direction = matcher(seen(example).flatten(2))
    texts = {"UM": ("um", "one"), "DOIS": ("dois", "two"), "TRÊS": ("três", "three")}
    settings = {**DEFAULTS, "options": 3, "minSimilarity": 0.0, "sure": 1.0}
    write_onnx(matcher, metadata_for(list(texts), texts, "test", **settings), folder / "tiny-libras-signs.onnx")
    columns = [i for i in range(162) if example[:, i].any()]
    (folder / "tiny-libras-signs.json").write_text(json.dumps(
        {"columns": columns, "frames": example[:, columns].round(4).tolist(),
         "expected": {"similarity": similarity[0].tolist(), "direction": direction[0].tolist()}}), encoding="utf-8")


def sources_in(folder: Path, names: Iterable[str]) -> list[str]:
    return [name for name in names if (folder / f"{name}.json").exists()]


# How the site uses the answers: see docs/ml/libras-signs.md.
DEFAULTS = {"options": 12, "minSimilarity": 0.5, "shortest": 7, "longest": 60, "scale": 20, "sure": 0.9, "enoughPeople": 2,
            "ownExample": 0.05}


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    command = commands.add_parser("train")
    command.add_argument("output", type=Path)
    command.add_argument("folder", type=Path)
    command.add_argument("--alike", type=Path)
    command.add_argument("--fold", type=int)
    command.add_argument("--seed", type=int, default=0)
    command.add_argument("--steps", type=int, default=2500)
    command = commands.add_parser("look")
    command.add_argument("output", type=Path)
    command.add_argument("folder", type=Path)
    command.add_argument("--runs", type=Path, nargs="+", required=True)
    command = commands.add_parser("export")
    command.add_argument("output", type=Path)
    command.add_argument("folder", type=Path)
    command.add_argument("--runs", type=Path, nargs="+", required=True)
    command.add_argument("--version", required=True)
    command = commands.add_parser("fixture")
    command.add_argument("folder", type=Path)
    args = parser.parse_args()
    if args.command == "fixture":
        write_fixture(args.folder)
        return
    libras = sources_in(args.folder, LISTED + RECORDED)
    if args.command == "train":
        torch.set_num_threads(1)
        clips = SignClips.load(args.folder, libras + sources_in(args.folder, (FOREIGN, *WEBCAMS)))
        alike = json.loads(args.alike.read_text(encoding="utf-8")) if args.alike else None
        save(train(clips, args.steps, args.seed, args.fold, alike), args.output, args.fold)
        return
    clips = SignClips.load(args.folder, libras)
    encoders = [restore(run) for run in args.runs]
    if args.command == "look":
        args.output.write_text(json.dumps(look(clips, encoders), ensure_ascii=False), encoding="utf-8")
    else:
        listed = examples_of(clips, encoders)
        metadata = metadata_for(listed.names, names_of_signs(), args.version, listed.people(), **DEFAULTS)
        write_onnx(matcher_of(encoders, listed.sign, listed.directions), metadata, args.output)
        print(f"{len(listed.names)} signs, {len(listed.sign)} examples, {args.output.stat().st_size / 1e6:.1f} MB")


if __name__ == "__main__":
    main()
