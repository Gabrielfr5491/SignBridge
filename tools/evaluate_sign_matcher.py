"""What a visitor of the site would get from sign_matcher.py, with signs and people the network never saw.

    python evaluate_sign_matcher.py signs_folder gloss.csv --runs run/a-0.pt run/a-1.pt --splitters run/cut-0.pt run/cut-1.pt

Each run left half of the signs and half of the people out of its training (``train_sign_matcher.py train --fold``).
Only recordings of a sign that was left out, by a person who was left out, are tested. They go through the same steps
as on the site: ``sign_splitter.py`` cuts the sign, the network compares it with every sign of the list, and the signs
said before and after help to choose (``LibrasSignContext`` and ``LibrasSignConversation`` on the server). The counts of
which signs follow each other come from nine tenths of the sentences of gloss.csv; the places in a sentence, from the
other tenth. Every sign weighs the same, however many recordings it has.

The last table is of real sentences, made without stopping (``cut_sentence_signs.py``). Neither the network, nor the
splitter (``train_sign_splitter.py train --sentences --fold``), nor the examples of the list come from the person who
made the sentence, or from anyone else making that sentence.
"""

from __future__ import annotations

import argparse
from collections import Counter, defaultdict
from dataclasses import dataclass, replace
from functools import cached_property
from pathlib import Path
from typing import Callable, Iterable, Sequence

import numpy as np
import torch

from count_sign_pairs import SERVICE_SHARE, count, sentences, service_signs
from cut_sentence_signs import Sentence
from libras_vocabulary import one_name
from sign_clips import SignClips, restore_splitter
from sign_matcher import MOMENTS, embed, moments
from sign_splitter import MOST_JOINED, SignSplitter, cut, cuts, join
from train_sign_matcher import (
    DEFAULTS, LISTED, OPEN, RECORDED, Examples, examples_of, fold_of_person, fold_of_sentence, fold_of_sign, restore,
    sources_in,
)
from train_sign_splitter import LibrasSentences, overlap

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


def closest(directions: np.ndarray, listed: Examples, use: np.ndarray) -> np.ndarray:
    """Similarity of each direction with the closest example of every sign, given which examples are in the list."""
    found = np.full((len(directions), len(listed.names)), -1.0, np.float32)
    for row, similarity in zip(found, directions @ listed.directions.numpy()[use].T):
        np.maximum.at(row, listed.sign[use], similarity)
    return found


def trusted(listed: Examples, use: np.ndarray) -> np.ndarray:
    """Signs that several people were recorded making. They may go into the message without asking."""
    people = replace(listed, sign=listed.sign[use], person=listed.person[use], in_sentences=listed.in_sentences[use]).people()
    return np.array([people[name] >= ENOUGH_PEOPLE for name in listed.names])


Look = tuple[np.ndarray, np.ndarray]  # for every sign of the list: similarity, and whether it is trusted


@dataclass
class Takes:
    """Recordings of signs and people the network did not see."""

    listed: Examples
    sign: np.ndarray  # of each recording, its place in the list
    person: np.ndarray
    source: np.ndarray
    directions: np.ndarray
    cut_badly: int  # recordings the splitter did not see as one sign

    def look(self, i: int, own: np.ndarray) -> Look:
        """``own`` says which examples of the sign being tested are in the list. The ones of the same person never are."""
        use = (self.listed.person != self.person[i]) & ((self.listed.sign != self.sign[i]) | own)
        return closest(self.directions[i][None], self.listed, use)[0], trusted(self.listed, use)

    @cached_property
    def new(self) -> list[Look]:
        """As for most of the list: nobody was recorded making the sign for us, there is only the avatar or the Signbank."""
        return [self.look(i, self.listed.person == "") for i in range(len(self.sign))]


def seen_as(encoders: Sequence[torch.nn.Module], signs: Sequence[np.ndarray]) -> np.ndarray:
    """The direction of each sign, given its frames, as the site computes it."""
    points = torch.from_numpy(np.stack([moments(frames, MOMENTS) for frames in signs])).view(-1, MOMENTS, 54, 3)
    with torch.no_grad():
        return embed(encoders, points).numpy()


def cut_out(frames: np.ndarray, examples: np.ndarray, encoders: Sequence[torch.nn.Module], splitter: SignSplitter
            ) -> tuple[list[tuple[int, int]], np.ndarray]:
    """The signs in it as the site finds them, given the examples of its list: first and last frame, and direction."""
    pieces = cuts(splitter, frames) if len(frames) >= 4 else []
    spans = [(a, b) for a in range(len(pieces)) for b in range(a, min(len(pieces), a + MOST_JOINED))]
    if not spans:
        return [], np.zeros((0, 0), np.float32)
    directions = seen_as(encoders, [cut(frames, pieces[a][0], pieces[b][1]) for a, b in spans])
    alike = dict(zip(spans, (directions @ examples.T).max(1)))
    signs = join(lambda a, b: alike[a, b], len(pieces))
    return [(pieces[a][0], pieces[b][1]) for a, b in signs], directions[[spans.index(sign) for sign in signs]]


def takes_of(clips: SignClips, listed: Examples, encoders: Sequence[torch.nn.Module], splitter: SignSplitter,
             fold: int) -> Takes:
    examples, column = listed.directions.numpy(), {name: k for k, name in enumerate(listed.names)}
    shown = {listed.names[k] for k in listed.sign[listed.person == ""]}
    tested, found, bad = [], [], 0
    # Not the recordings of the site: the ones from the translator are of signs that it had already found.
    for i in np.flatnonzero(np.isin(clips.sources, OPEN)):
        name, person = one_name(clips.signs[i]), fold_of_person(clips.people[i])
        if fold_of_sign(clips.signs[i]) != fold or person not in (None, fold) or name not in shown:
            continue
        others = (listed.person == "") | ((listed.person != clips.people[i]) & (listed.sign != column[name]))
        signs, directions = cut_out(clips.frames(i), examples[others], encoders, splitter)
        if len(signs) != 1:
            bad += 1
            continue
        tested.append(i)
        found.append(directions[0])
    return Takes(listed, np.array([column[one_name(clips.signs[i])] for i in tested]), clips.people[tested],
                 clips.sources[tested], np.stack(found), bad)


@dataclass
class Spoken:
    """What the site makes of a sentence made without stopping."""

    signs: list[int]  # the ones of the list that are in it
    piece: list[int | None]  # what was found in the place of each one, if anything
    looks: list[Look]  # of everything that was found


def spoken(sentence: Sentence, listed: Examples, use: np.ndarray, encoders: Sequence[torch.nn.Module],
           splitter: SignSplitter) -> Spoken:
    """``use``: which examples are in the list. The ones of the person who made the sentence never are."""
    column, use = {name: k for k, name in enumerate(listed.names)}, use & (listed.person != sentence.person)
    frames = np.asarray(sentence.frames, np.float32)
    found, directions = cut_out(frames, listed.directions.numpy()[use], encoders, splitter)
    known = [(column[one_name(sign)], span) for sign, span in sentence.signs if one_name(sign) in column]
    several = trusted(listed, use)
    return Spoken([sign for sign, _ in known], [piece_at(span, found) for _, span in known],
                  [(row, several) for row in closest(directions, listed, use)] if found else [])


def piece_at(sign: tuple[int, int], found: Sequence[tuple[int, int]]) -> int | None:
    """What was found at the time of a sign: they share at least half of the time that any of them takes."""
    shares = [overlap((sign[0], sign[1] + 1), piece) for piece in found]
    return int(np.argmax(shares)) if shares and max(shares) >= 0.5 else None


class Tally:
    """Shares in which every sign weighs the same."""

    def __init__(self) -> None:
        self.places, self.sure = defaultdict(list), []

    def add(self, chance: np.ndarray, trusted: np.ndarray, right: int) -> None:
        self.places[right].append(int((chance > chance[right]).sum()))
        best = int(chance.argmax())
        likely = float(chance[best] / chance.sum()) if trusted[best] else 0.0
        self.sure.append((right, likely, best == right))

    def miss(self, right: int) -> None:
        """Nothing was found where this sign was made."""
        self.places[right].append(np.inf)
        self.sure.append((right, 0.0, False))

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


def given(look: Look, usual: np.ndarray, scale: float) -> Look:
    """How likely every sign is, up to a factor. ``usual``: log-probability of each one before looking."""
    score = scale * look[0] + usual
    return np.exp(score - score.max()), look[1]


def report(groups: Sequence[Takes], known: Sequence[Sequence[str]], new: Sequence[Sequence[str]], scale: float) -> None:
    names = groups[0].listed.names
    context, column = Context(known, names), {name: k for k, name in enumerate(names)}
    alone, rare = context.after(None)[:-1], Context(known, names, frozenset()).after(None)[:-1] + np.log(1 - SERVICE_SHARE)
    print(f"{len(names)} signs. Recordings tested: {sum(len(t.sign) for t in groups)}; not seen as one sign: "
          f"{sum(t.cut_badly for t in groups)}")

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
                tally.add(*given(takes.new[i], usual, scale), sign)
        print(f"| {title} | {tally} |", flush=True)

    heading("One sign alone, with examples of other people too")
    for source in ("world", "minds", "signedu"):
        for title, most, in_sentences in (("one other person", 1, False), ("everyone else", None, False),
                                          ("everyone else, in sentences too", None, True)):
            tally, rng = Tally(), np.random.default_rng(1)
            for takes in groups:
                listed = takes.listed
                recorded = (listed.person != "") & (in_sentences | ~listed.in_sentences)
                people = Counter(sign for sign, _ in set(zip(listed.sign[recorded & ~listed.in_sentences],
                                                             listed.person[recorded & ~listed.in_sentences])))
                which = (takes.source == source) & np.array([people[sign] > 1 for sign in takes.sign], bool)
                for i in sample(takes, which, rng):
                    own = np.flatnonzero(recorded & (listed.sign == takes.sign[i]) & (listed.person != takes.person[i]))
                    use = listed.person == ""
                    use[rng.permutation(own)[:most]] = True
                    tally.add(*given(takes.look(i, use), alone, scale), takes.sign[i])
            if tally.sure:
                print(f"| {source}, {title} | {tally} |", flush=True)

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
                look = after_teaching(takes, i, taught[title]) if title in taught else takes.new[i]
                if look is not None:
                    tally.add(*given(look, value(before, after), scale), takes.sign[i])
        print(f"| {title} | {tally} |", flush=True)

    heading("Sentences put together from single recordings, nobody says which sign it was")
    can = {}
    for number, takes in enumerate(groups):
        for sign in np.unique(takes.sign):
            can[int(sign)] = number, np.flatnonzero(takes.sign == sign)
    rows = ([column.get(sign) for sign in sentence] for sentence in new if 2 <= len(sentence) <= 8)
    chosen = [row for row in rows if all(sign in can for sign in row)]
    for title, confirmed in (("at once", False), ("each sign confirmed before the next", True)):
        tally, rng = Tally(), np.random.default_rng(1)
        for row in chosen:
            looks, several = zip(*(groups[can[s][0]].new[rng.choice(can[s][1])] for s in row))
            for k, sign in enumerate(row):
                if confirmed or k == 0:
                    found = chances(looks[: k + 1] if confirmed else looks, context, scale, dict(enumerate(row[:k])))
                tally.add(found[k], several[k], sign)
        print(f"| {title}, {len(chosen)} sentences | {tally} |", flush=True)


def report_spoken(plain: Sequence[Spoken], taught: Sequence[Spoken], context: Context, scale: float) -> None:
    """``plain``: with examples made alone. ``taught``: also with what was cut out of other sentences of other people."""
    usual = context.after(None)[:-1]
    places = [piece is not None for said in taught for piece in said.piece]
    print(f"\n{len(taught)} real sentences. Signs of the list in them: {len(places)}; found as one sign: {np.mean(places):.0%}")
    heading("Real sentences, made without stopping")
    for title, heard, together in (("each sign by itself, examples made alone", plain, False),
                                   ("each sign by itself, examples from other sentences too", taught, False),
                                   ("the same, and the signs around it help", taught, True)):
        tally = Tally()
        for said in heard:
            if together and said.looks:
                found = [(row, said.looks[0][1]) for row in chances([look for look, _ in said.looks], context, scale)]
            else:
                found = [given(look, usual, scale) for look in said.looks]
            for sign, piece in zip(said.signs, said.piece):
                if piece is None:
                    tally.miss(sign)
                else:
                    tally.add(*found[piece], sign)
        print(f"| {title} | {tally} |", flush=True)


def after_teaching(takes: Takes, i: int, same: bool, others: int = 12) -> Look | None:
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
    look, known = (row.copy() for row in takes.new[i])
    for k in taught:
        alike = float(takes.directions[i] @ takes.directions[k]) + OWN_EXAMPLE
        look[takes.sign[k]] = max(look[takes.sign[k]], alike)
        known[takes.sign[k]] = True
    return look, known


def not_signs(clips: SignClips, listed: Examples, encoders: Sequence[torch.nn.Module], splitter: SignSplitter) -> None:
    """How often something is offered: for a sign, and for hands that only go up and down."""
    examples = listed.directions.numpy()[listed.person == ""]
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


def by_fold(files: Sequence[Path], read: Callable[[Path], torch.nn.Module]) -> dict[int, list[torch.nn.Module]]:
    folds = defaultdict(list)
    for file in files:
        folds[torch.load(file, weights_only=True)["fold"]].append(read(file))
    if min(folds) < 0:
        raise ValueError("What learned from everything cannot be tested.")
    return dict(sorted(folds.items()))


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", type=Path)
    parser.add_argument("corpus", type=Path)
    parser.add_argument("--runs", type=Path, nargs="+", required=True)
    parser.add_argument("--splitters", type=Path, nargs="+", required=True)
    parser.add_argument("--scale", type=float, default=DEFAULTS["scale"])
    args = parser.parse_args()
    clips = SignClips.load(args.folder, sources_in(args.folder, LISTED + RECORDED))
    splitters = {fold: splitter for fold, [splitter] in by_fold(args.splitters, restore_splitter).items()}
    groups, plain, taught = [], [], []
    for fold, encoders in by_fold(args.runs, restore).items():
        listed = examples_of(clips.only(np.array([fold_of_sentence(text) != fold for text in clips.texts])), encoders)
        groups.append(takes_of(clips, listed, encoders, splitters[fold], fold))
        for sentence in LibrasSentences(args.folder, fold).left_out:
            plain.append(spoken(sentence, listed, ~listed.in_sentences, encoders, splitters[fold]))
            taught.append(spoken(sentence, listed, listed.sign >= 0, encoders, splitters[fold]))
    names = groups[0].listed.names
    if any(takes.listed.names != names for takes in groups):
        raise ValueError("Some signs are only known from the sentences of one half.")
    found = sentences(args.corpus, frozenset(names))
    last = np.random.default_rng(0).random(len(found)) < 0.1
    known = [s for s, x in zip(found, last) if not x]
    report(groups, known, [s for s, x in zip(found, last) if x], args.scale)
    report_spoken(plain, taught, Context(known, names), args.scale)
    print()
    not_signs(clips, listed, encoders, splitters[fold])


if __name__ == "__main__":
    main()
