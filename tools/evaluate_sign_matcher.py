"""What a visitor of the site would get from sign_matcher.py, with signs and people the network never saw.

    python evaluate_sign_matcher.py signs_folder splitter.pt gloss.csv --runs run/a-0.pt run/a-1.pt

Each run left half of the signs and half of the people out of its training (``train_sign_matcher.py train --fold``).
Only recordings of a sign that was left out, by a person who was left out, are tested. They go through the same steps
as on the site: ``sign_splitter.py`` cuts the sign, the network compares it with every sign of the list, and the signs
said before and after help to choose (``LibrasSignContext`` and ``LibrasSignConversation`` on the server). The counts of
which signs follow each other come from nine tenths of the sentences of gloss.csv; the places in a sentence, from the
other tenth. Every sign weighs the same, however many recordings it has.
"""

from __future__ import annotations

import argparse
from collections import defaultdict
from dataclasses import dataclass
from functools import cached_property
from pathlib import Path
from typing import Callable, Iterable, Sequence

import numpy as np
import torch

from count_sign_pairs import SERVICE_SHARE, count, sentences, service_signs
from libras_vocabulary import one_name
from sign_clips import SignClips, restore_splitter
from sign_matcher import MOMENTS, embed, moments
from sign_splitter import MOST_JOINED, SignSplitter, cut, cuts, join
from train_sign_matcher import (
    DEFAULTS, LISTED, OPEN, RECORDED, example_rows, fold_of_person, fold_of_sign, restore, sources_in,
)

CANDIDATES = 120  # of each place, as on the server
UNSEEN = 0.3  # what a sign that never appears in the sentences counts as
OPTIONS = (1, 4, 12)
SURE = (0.8, 0.9, 0.95, 0.98)
MOST = 12  # recordings tested of each sign
OWN_EXAMPLE = DEFAULTS["ownExample"]
ENOUGH_PEOPLE = DEFAULTS["enoughPeople"]


class Context:
    """The same numbers as LibrasSignContext.Follow, for all signs at once. ``None`` is the edge of a sentence."""

    def __init__(self, corpus: Iterable[Sequence[str]], signs: Sequence[str], service: frozenset[str] = service_signs()) -> None:
        counts = count(corpus, signs, service)
        self.edge = len(signs)
        times = np.array(counts["times"]) + UNSEEN
        self.common = times / times.sum()
        self.totals, self.kinds = np.array(counts["totals"], float), np.array(counts["kinds"], float)
        starts = np.array(counts["starts"])
        self.first = np.repeat(np.arange(self.edge + 1), np.diff(starts))
        self.second, self.pairs = np.array(counts["next"]), np.array(counts["pairs"], float)
        self.starts = starts

    def after(self, sign: int | None) -> np.ndarray:
        """Log-probability of every sign right after this one."""
        sign = self.edge if sign is None else sign
        if not self.totals[sign]:
            return np.log(self.common)
        chance = self.kinds[sign] * self.common
        own = slice(self.starts[sign], self.starts[sign + 1])
        chance[self.second[own]] += self.pairs[own]
        return np.log(chance / (self.totals[sign] + self.kinds[sign]))

    def before(self, sign: int | None) -> np.ndarray:
        """Log-probability of this sign right after every sign."""
        sign = self.edge if sign is None else sign
        chance = self.kinds * self.common[sign]
        own = self.second == sign
        chance[self.first[own]] += self.pairs[own]
        known = self.totals > 0
        return np.log(np.where(known, chance / np.maximum(self.totals + self.kinds, 1), self.common[sign]))


def chances(similarity: Sequence[np.ndarray], context: Context, scale: float, known: dict[int, int] | None = None
            ) -> list[np.ndarray]:
    """How likely every sign is in each place of a sentence, as LibrasSignConversation.Decide. ``known``: confirmed places."""
    known = known or {}
    signs = [np.array([known[k]]) if k in known else np.argsort(-row)[:CANDIDATES] for k, row in enumerate(similarity)]
    looks = [np.zeros(1) if k in known else scale * row[signs[k]] for k, row in enumerate(similarity)]
    follow = [np.stack([context.after(sign)[later] for sign in own]) for own, later in zip(signs, signs[1:])]
    total = lambda values, axis: np.logaddexp.reduce(values, axis)
    before = [looks[0] + context.after(None)[signs[0]]]
    for k in range(1, len(signs)):
        before.append(looks[k] + total(before[-1][:, None] + follow[k - 1], 0))
    after = [np.zeros(len(signs[-1]))]
    for k in range(len(signs) - 2, -1, -1):
        after.insert(0, total(follow[k] + looks[k + 1] + after[0], 1))
    found = []
    for own, a, b in zip(signs, before, after):
        row = np.zeros(len(similarity[0]))
        row[own] = np.exp(a + b - total(a + b, 0))
        found.append(row)
    return found


@dataclass
class Looks:
    """What each recording looks like, given some of the examples of the list."""

    similarity: np.ndarray  # (recordings, signs)
    trusted: np.ndarray  # the same shape: signs that may go into the message without asking

    def of(self, i: int) -> tuple[np.ndarray, np.ndarray]:
        return self.similarity[i], self.trusted[i]


@dataclass
class Takes:
    """Recordings of signs and people the network did not see, compared with the examples of the list."""

    names: list[str]  # the signs of the list
    sign: np.ndarray  # of each recording, its place in the list
    person: np.ndarray
    source: np.ndarray
    directions: np.ndarray
    of_example: np.ndarray  # similarity of each recording with each example
    example_sign: np.ndarray
    example_person: np.ndarray  # empty for the ones of the avatar and of the Signbank
    cut_badly: int  # recordings the splitter did not see as one sign

    def looks(self, own: Callable[[int], np.ndarray]) -> Looks:
        """``own`` says which examples of the sign being tested are in the list. The ones of the same person never are."""
        rows = np.full((len(self.sign), len(self.names)), -1.0, np.float32)
        people = np.zeros(rows.shape, int)
        for i, sign in enumerate(self.sign):
            use = (self.example_person != self.person[i]) & ((self.example_sign != sign) | own(i))
            np.maximum.at(rows[i], self.example_sign[use], self.of_example[i, use])
            recorded = {pair for pair in zip(self.example_sign[use], self.example_person[use]) if pair[1]}
            np.add.at(people[i], [shown for shown, _ in recorded], 1)
        return Looks(rows, people >= ENOUGH_PEOPLE)

    @cached_property
    def new(self) -> Looks:
        """As for most of the list: nobody was recorded making the sign for us, there is only the avatar or the Signbank."""
        return self.looks(lambda i: self.example_person == "")


def seen_as(encoders: Sequence[torch.nn.Module], signs: Sequence[np.ndarray]) -> np.ndarray:
    """The direction of each sign, given its frames, as the site computes it."""
    points = torch.from_numpy(np.stack([moments(frames, MOMENTS) for frames in signs])).view(-1, MOMENTS, 54, 3)
    with torch.no_grad():
        return embed(encoders, points).numpy()


def takes_of(clips: SignClips, encoders: Sequence[torch.nn.Module], fold: int, splitter: SignSplitter) -> Takes:
    names, owner, examples, people = example_rows(clips, encoders)
    examples, column = examples.numpy(), {name: k for k, name in enumerate(names)}
    listed = {names[k] for k in owner[people == ""]}
    tested, found, bad = [], [], 0
    # Not the recordings of the site: the ones from the translator are of signs that it had already found.
    for i in np.flatnonzero(np.isin(clips.sources, OPEN)):
        name, person = one_name(clips.signs[i]), fold_of_person(clips.people[i])
        if fold_of_sign(clips.signs[i]) != fold or person not in (None, fold) or name not in listed:
            continue
        frames = clips.frames(i)
        pieces = cuts(splitter, frames)
        spans = [(a, b) for a in range(len(pieces)) for b in range(a, min(len(pieces), a + MOST_JOINED))]
        if not spans:
            bad += 1
            continue
        directions = seen_as(encoders, [cut(frames, pieces[a][0], pieces[b][1]) for a, b in spans])
        others = (people == "") | ((people != clips.people[i]) & (owner != column[name]))
        likeness = dict(zip(spans, (directions @ examples[others].T).max(1)))
        signs = join(lambda a, b: likeness[a, b], len(pieces))
        if len(signs) != 1:
            bad += 1
            continue
        tested.append(i)
        found.append(directions[spans.index(signs[0])])
    directions = np.stack(found)
    return Takes(names, np.array([column[one_name(clips.signs[i])] for i in tested]), clips.people[tested],
                 clips.sources[tested], directions, directions @ examples.T, owner, people, bad)


class Tally:
    """Shares in which every sign weighs the same."""

    def __init__(self) -> None:
        self.places, self.sure = defaultdict(list), []

    def add(self, chance: np.ndarray, trusted: np.ndarray, right: int) -> None:
        self.places[right].append(int((chance > chance[right]).sum()))
        best = int(chance.argmax())
        likely = float(chance[best] / chance.sum()) if trusted[best] else 0.0
        self.sure.append((right, likely, best == right))

    def __str__(self) -> str:
        among = [np.mean([np.mean(np.array(p) < n) for p in self.places.values()]) for n in OPTIONS]
        weight = np.array([1 / len(self.places[right]) for right, *_ in self.sure])
        likely, good = (np.array(v) for v in list(zip(*self.sure))[1:])
        cells = [f"{len(self.places)}", *(f"{share:.0%}" for share in among)]
        for limit in SURE:
            sure = weight * (likely >= limit)
            cells.append(f"{(sure * good).sum() / weight.sum():.1%} / {(sure * ~good).sum() / weight.sum():.1%}")
        return " | ".join(cells)


def heading(first: str) -> None:
    limits = " | ".join(f"Not asked from {limit}: right / wrong" for limit in SURE)
    print(f"\n| {first} | Signs | {' | '.join('First' if n == 1 else f'Among {n}' for n in OPTIONS)} | {limits} |", flush=True)
    print("| --- |" + " ---: |" * (1 + len(OPTIONS) + len(SURE)))


def sample(takes: Takes, which: np.ndarray, rng: np.random.Generator) -> Iterable[int]:
    for sign in np.unique(takes.sign[which]):
        own = np.flatnonzero(which & (takes.sign == sign))
        yield from rng.permutation(own)[:MOST]


def report(groups: Sequence[Takes], known: Sequence[Sequence[str]], new: Sequence[Sequence[str]], scale: float) -> None:
    names = groups[0].names
    context, column = Context(known, names), {name: k for k, name in enumerate(names)}
    alone, rare = context.after(None)[:-1], Context(known, names, frozenset()).after(None)[:-1] + np.log(1 - SERVICE_SHARE)
    print(f"{len(names)} signs. Recordings tested: {sum(len(t.sign) for t in groups)}; not seen as one sign: "
          f"{sum(t.cut_badly for t in groups)}")

    def given(look: tuple[np.ndarray, np.ndarray], usual: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
        score = scale * look[0] + usual
        return np.exp(score - score.max()), look[1]

    heading("One sign alone, only the avatar or the Signbank as example")
    sources = np.unique(np.concatenate([takes.source for takes in groups]))
    rows = [("in the lists for customer service", None, False), *((f"the same, {source}", source, False) for source in sources),
            ("if they were not in those lists", None, True)]
    for title, source, outside in rows:
        tally, rng = Tally(), np.random.default_rng(1)
        for takes in groups:
            for i in sample(takes, takes.source == source if source else takes.source != "", rng):
                usual, sign = alone.copy(), takes.sign[i]
                if outside:
                    usual[sign] = rare[sign]
                tally.add(*given(takes.new.of(i), usual), sign)
        print(f"| {title} | {tally} |", flush=True)

    heading("One sign alone, with examples of other people too")
    for source in ("world", "minds", "signedu"):
        for most in (1, 99):
            tally, rng = Tally(), np.random.default_rng(1)
            for takes in groups:
                def others(i: int) -> np.ndarray:
                    own = np.flatnonzero((takes.example_sign == takes.sign[i]) & (takes.example_person != "")
                                         & (takes.example_person != takes.person[i]))
                    chosen = np.isin(np.arange(len(takes.example_sign)), rng.permutation(own)[:most])
                    return (takes.example_person == "") | chosen
                recorded = {sign for sign in np.unique(takes.sign)
                            if len(set(takes.example_person[takes.example_sign == sign]) - {""}) > 1}
                which = (takes.source == source) & np.isin(takes.sign, list(recorded))
                looks = takes.looks(others)
                for i in sample(takes, which, rng):
                    tally.add(*given(looks.of(i), alone), takes.sign[i])
            if tally.sure:
                print(f"| {source}, {'one other person' if most == 1 else 'everyone else'} | {tally} |", flush=True)

    places = defaultdict(list)
    for sentence in new:
        row = [None, *(column.get(sign) for sign in sentence), None]
        for before, sign, after in zip(row, row[1:], row[2:]):
            places[sign].append((before, after))
    heading("In a sentence")
    usual = {
        "nothing else is known": lambda before, after: alone,
        "the sign before is known": lambda before, after: context.after(before)[:-1],
        "the ones before and after are known": lambda before, after: context.after(before)[:-1] + context.before(after)[:-1],
    }
    taught = {"the one before is known, and the person made up to 12 other signs before": False,
              "the one before is known, and the person made the sign once before": True}
    usual |= dict.fromkeys(taught, usual["the sign before is known"])
    for title, value in usual.items():
        tally, rng = Tally(), np.random.default_rng(1)
        for takes in groups:
            for i in sample(takes, np.array([bool(places.get(k)) for k in takes.sign]), rng):
                own = places[takes.sign[i]]
                before, after = own[rng.integers(len(own))]
                look = after_teaching(takes, i, taught[title]) if title in taught else takes.new.of(i)
                if look is not None:
                    tally.add(*given(look, value(before, after)), takes.sign[i])
        print(f"| {title} | {tally} |", flush=True)

    heading("Whole sentences, nobody says which sign it was")
    can = {}
    for number, takes in enumerate(groups):
        for sign in np.unique(takes.sign):
            can[int(sign)] = number, np.flatnonzero(takes.sign == sign)
    rows = ([column.get(sign) for sign in sentence] for sentence in new if 2 <= len(sentence) <= 8)
    chosen = [row for row in rows if all(sign in can for sign in row)]
    for title, confirmed in (("at once", False), ("each sign confirmed before the next", True)):
        tally, rng = Tally(), np.random.default_rng(1)
        for row in chosen:
            looks, trusted = zip(*(groups[can[s][0]].new.of(rng.choice(can[s][1])) for s in row))
            for k, sign in enumerate(row):
                if confirmed or k == 0:
                    found = chances(looks[: k + 1] if confirmed else looks, context, scale, dict(enumerate(row[:k])))
                tally.add(found[k], trusted[k], sign)
        print(f"| {title}, {len(chosen)} sentences | {tally} |", flush=True)


def after_teaching(takes: Takes, i: int, same: bool, others: int = 12) -> tuple[np.ndarray, np.ndarray] | None:
    """The person has already confirmed up to ``others`` other signs, and also this one if ``same``."""
    rng = np.random.default_rng(i)
    # Synae has a few recordings under two names, such as ACIMA and CIMA. They are not another sign.
    another = (takes.sign != takes.sign[i]) & (takes.directions @ takes.directions[i] < 0.999)
    mine = (takes.person == takes.person[i]) & (np.arange(len(takes.sign)) != i)
    again = np.flatnonzero(mine & (takes.sign == takes.sign[i]))
    if same and len(again) == 0:
        return None
    signs = rng.permutation(np.unique(takes.sign[mine & another]))[:others]
    taught = [rng.choice(np.flatnonzero(mine & another & (takes.sign == sign))) for sign in signs]
    if same:
        taught.append(rng.choice(again))
    look, trusted = (row.copy() for row in takes.new.of(i))
    for k in taught:
        alike = float(takes.directions[i] @ takes.directions[k]) + OWN_EXAMPLE
        look[takes.sign[k]] = max(look[takes.sign[k]], alike)
        trusted[takes.sign[k]] = True
    return look, trusted


def not_signs(clips: SignClips, encoders: Sequence[torch.nn.Module], splitter: SignSplitter) -> None:
    """How often something is offered: for a sign, and for hands that only go up and down."""
    _, _, examples, people = example_rows(clips, encoders)
    examples = examples.numpy()[people == ""]
    kinds: dict[str, list[float]] = {"a sign": [], "hands up and down": []}
    for i in np.flatnonzero(np.isin(clips.sources, ("minds", "world", "synae", "signedu"))):
        frames, (a, b) = clips.frames(i), (clips.itself[i] - clips.raised[i][0]).astype(int)
        for kind, seen in zip(kinds, (frames, np.concatenate([frames[: max(a, 1)], frames[b + 1 :]]))):
            pieces = cuts(splitter, seen) if len(seen) >= 4 else []
            alike = seen_as(encoders, [cut(seen, *piece) for piece in pieces]) @ examples.T if pieces else np.zeros(1)
            kinds[kind].append(float(alike.max()))
    limits = (0.05, 0.3, 0.4, 0.45, 0.5, 0.55, 0.6, 0.65)
    print("| Offered from this similarity on | " + " | ".join(map(str, limits)) + " |")
    print("| --- |" + " ---: |" * len(limits))
    for kind, best in kinds.items():
        print(f"| {kind} | " + " | ".join(f"{np.mean(np.array(best) >= limit):.0%}" for limit in limits) + " |", flush=True)


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", type=Path)
    parser.add_argument("splitter", type=Path)
    parser.add_argument("corpus", type=Path)
    parser.add_argument("--runs", type=Path, nargs="+", required=True)
    parser.add_argument("--scale", type=float, default=DEFAULTS["scale"])
    args = parser.parse_args()
    clips = SignClips.load(args.folder, sources_in(args.folder, LISTED + RECORDED))
    splitter = restore_splitter(args.splitter)
    folds = defaultdict(list)
    for run in args.runs:
        folds[torch.load(run, weights_only=True)["fold"]].append(restore(run))
    if min(folds) < 0:
        raise ValueError("A run that learned from everything cannot be tested.")
    groups = [takes_of(clips, encoders, fold, splitter) for fold, encoders in sorted(folds.items())]
    found = sentences(args.corpus, frozenset(groups[0].names))
    last = np.random.default_rng(0).random(len(found)) < 0.1
    report(groups, [s for s, x in zip(found, last) if not x], [s for s, x in zip(found, last) if x], args.scale)
    print()
    not_signs(clips, next(iter(folds.values())), splitter)


if __name__ == "__main__":
    main()
