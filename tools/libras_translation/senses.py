"""The words whose sign depends on the words around: "a febre não baixar" and "baixar o arquivo" are two signs.

People wrote few of them in VLibrasBD, and the network often takes the usual one. Each line of `senses.txt` says the sign of
some words, and in parentheses the words that have to be around. A comma separates words that can take the same place, and
"_" is no word: "(febre _,não) baixar,baixou" is "febre baixar", "febre baixou", "febre não baixar" and "febre não baixou".
A comma by itself is the comma of the sentence: "(a) conta (, por favor)".
`LibrasSignChoices.cs` reads the list from the exported file.
"""

from __future__ import annotations

import itertools
from collections.abc import Iterator, Sequence
from dataclasses import dataclass
from pathlib import Path

SENSES = Path(__file__).resolve().parent / "senses.txt"
NOTHING = "_"
Run = tuple[str, ...]


@dataclass(frozen=True)
class Sense:
    """The words from `at` to `at + size`, inside a run, are said with that movement. `name` is how the list calls it."""

    at: int
    size: int
    movement: int
    name: str


def read_senses(movements, longest: int, path: Path = SENSES) -> dict[Run, list[Sense]]:
    out: dict[Run, list[Sense]] = {}
    for line in path.read_text(encoding="utf-8").splitlines():
        patterns, sign = (part.strip() for part in line.rsplit("|", 1))
        for pattern in patterns.split(" / "):
            for run, at, size in runs(pattern):
                if len(run) > longest:
                    raise ValueError(f"More than {longest} words: {' '.join(run)}")
                sense = Sense(at, size, movements.of_name[sign], sign)
                known = out.setdefault(run, [])
                if any(other.at == at and other.movement != sense.movement for other in known):
                    raise ValueError(f"Two signs for one word: {' '.join(run)}")
                if sense not in known:
                    known.append(sense)
    return out


def runs(pattern: str) -> Iterator[tuple[Run, int, int]]:
    """The runs of words that a pattern stands for, each one with the place of the words that have the sign, and how many."""
    places, around = [], False
    for part in pattern.split():
        around |= part.startswith("(")
        words = part.strip("()")
        places.append([(word, around) for word in ([words] if words == "," else words.split(","))])
        around &= not part.endswith(")")
    for words in itertools.product(*places):
        kept = [(word, outside) for word, outside in words if word != NOTHING]
        own = [i for i, (_, outside) in enumerate(kept) if not outside]
        yield tuple(word for word, _ in kept), own[0], len(own)


def senses_in(words: Sequence[str], senses: dict[Run, list[Sense]], longest: int) -> dict[int, Sense]:
    """The sense of each word that has one there, by its place. The one that needs more words around wins, and a word that is
    a part of another sense, like "luz" in "apagar a luz", has none."""
    found: dict[int, Sense] = {}
    for size in range(1, longest + 1):
        for start in range(len(words) - size + 1):
            for sense in senses.get(tuple(words[start : start + size]), ()):
                found[start + sense.at] = sense
    out: dict[int, Sense] = {}
    end = 0
    for at in sorted(found):
        if at >= end:
            out[at], end = found[at], at + found[at].size
    return out
