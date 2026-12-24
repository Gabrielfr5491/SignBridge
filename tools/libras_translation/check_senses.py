"""Compares senses.txt with what people signed in VLibrasBD.

    python tools/libras_translation/check_senses.py --corpus gloss.csv [SIGN ...]

For each sign of the list: how many sentences have one of its runs of words, and in how many of them people used that
movement. For the signs that are named, also the sentences where they did not.
"""

from __future__ import annotations

import argparse
import collections
from collections.abc import Iterable
from pathlib import Path

from candidates import LONGEST_PHRASE, normal
from corpus import Movements, Pair, movements_of, read
from senses import Run, Sense, read_senses, senses_in
from text_tokens import tokens

CACHE = Path.home() / ".cache/signbridge-avatar-signs"


def uses(pairs: Iterable[Pair], senses: dict[Run, list[Sense]], movements: Movements) -> dict[str, list[tuple[bool, Pair]]]:
    """The sentences that each sign of the list speaks about, and whether people used it there."""
    out: dict[str, list[tuple[bool, Pair]]] = collections.defaultdict(list)
    for pair in pairs:
        said = set(movements_of(pair.signs, movements))
        for sense in senses_in([normal(token) for token in tokens(pair.text)], senses, LONGEST_PHRASE).values():
            out[sense.name].append((sense.movement in said, pair))
    return out


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--corpus", type=Path, required=True)
    parser.add_argument("signs", nargs="*")
    args = parser.parse_args()
    movements = Movements.load(CACHE)
    found = uses(read(args.corpus), read_senses(movements, LONGEST_PHRASE), movements)
    for name, pairs in sorted(found.items(), key=lambda item: -len(item[1])):
        print(f"{name:24s}{len(pairs):6d} sentences, people used it in {sum(agrees for agrees, _ in pairs) / len(pairs):.0%}")
        for _, pair in (one for one in pairs if name in args.signs and not one[0]):
            print(f"    {pair.text}  |  {' '.join(pair.signs)}")


if __name__ == "__main__":
    main()
