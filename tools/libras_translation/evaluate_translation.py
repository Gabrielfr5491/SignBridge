"""Compares the translations with the ones people made for sentences kept out of the training.

    python tools/libras_translation/evaluate_translation.py --model model.pt --lexicon lexicon.pkl --each 1500

Two signs are the same when their movement is. "In order" is the longest run of signs in the same order; "whole" counts the
sentences with exactly the same signs, in any order. Several translations of a sentence can be right, so 100% is not the goal.
"""

from __future__ import annotations

import argparse
import collections
import pickle
import random
from collections.abc import Callable, Hashable, Sequence
from pathlib import Path

import torch
from text_tokens import fold
from translate import Translator


def in_order(a: Sequence[Hashable], b: Sequence[Hashable]) -> int:
    """Length of the longest common subsequence."""
    row = [0] * (len(b) + 1)
    for x in a:
        before = 0
        for i, y in enumerate(b, 1):
            before, row[i] = row[i], before + 1 if x == y else max(row[i], row[i - 1])
    return row[-1]


class Score:
    def __init__(self):
        self.wanted = self.given = self.right = self.ordered = self.whole = self.count = 0

    def add(self, wanted: list[Hashable], given: list[Hashable]) -> None:
        a, b = collections.Counter(wanted), collections.Counter(given)
        self.wanted += len(wanted)
        self.given += len(given)
        self.right += sum((a & b).values())
        self.ordered += in_order(wanted, given)
        self.whole += a == b
        self.count += 1

    def __str__(self) -> str:
        both = self.wanted + self.given
        return (
            f"{self.count:6d} sentences  found {self.right / self.wanted:.1%}  right {self.right / self.given:.1%}  "
            f"F1 {2 * self.right / both:.1%}  in order {2 * self.ordered / both:.1%}  whole {self.whole / self.count:.1%}"
        )


def key(name: str, movement: int | None) -> Hashable:
    return movement if movement is not None and not name.isdigit() else fold(name.split("&")[0]).upper()


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--lexicon", type=Path, required=True)
    parser.add_argument("--pack", type=Path, help="signs.json of the avatar: only what it can sign")
    parser.add_argument("--each", type=int, default=0, help="sentences of each kind; 0 is all of them")
    parser.add_argument("--beam", type=int, default=3)
    parser.add_argument("--threads", type=int, default=4)
    parser.add_argument("--show", type=int, default=0, help="also list the signs most often missed and added")
    args = parser.parse_args()
    torch.set_num_threads(args.threads)
    translator = Translator.load(args.model, args.lexicon, args.pack)
    with open(args.lexicon, "rb") as file:
        test = pickle.load(file)["texts"]["test"]
    evaluate(translator, test, lambda texts: [found[0] for found in translator(texts, args.beam)], args.each, args.show)


def evaluate(translator: Translator, test, translate: Callable, each: int, show: int) -> dict[str, Score]:
    kinds = collections.defaultdict(list)
    for example in test:
        kinds[example[2]].append(example)
    movements = translator.candidates.dictionary.movements
    scores = {}
    missed, added = collections.Counter(), collections.Counter()
    for kind in ("conversation", "other", "government"):
        examples = kinds[kind]
        if each and len(examples) > each:
            examples = random.Random(0).sample(examples, each)
        score = scores[kind] = Score()
        for (_, signs, _), found in zip(examples, translate([text for text, _, _ in examples])):
            wanted = {i: key(sign, movements[sign]) for i, sign in enumerate(signs)}
            given = {i: key(pick.name, pick.movement) for i, pick in enumerate(found.picks)}
            score.add(list(wanted.values()), list(given.values()))
            if kind == "conversation":
                names = {v: signs[i] for i, v in wanted.items()} | {v: found.picks[i].name for i, v in given.items()}
                a, b = collections.Counter(wanted.values()), collections.Counter(given.values())
                missed.update({names[k]: v for k, v in (a - b).items()})
                added.update({names[k]: v for k, v in (b - a).items()})
        print(f"{kind:13s}{score}", flush=True)
    if show:
        print("missed", " ".join(f"{name}:{count}" for name, count in missed.most_common(show)))
        print("added", " ".join(f"{name}:{count}" for name, count in added.most_common(show)))
    return scores


if __name__ == "__main__":
    main()
