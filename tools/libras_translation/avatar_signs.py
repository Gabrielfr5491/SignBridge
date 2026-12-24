"""Lists the signs that the avatar needs to say what people say in Libras. `tools/avatar_signs/build.py` puts them in the pack.

    python tools/libras_translation/avatar_signs.py --lexicon lexicon.pkl --out tools/avatar_signs/translation_signs.txt

They are the ones people used 3 times or more in VLibrasBD, the ones of customer service, the ones between "I" and "you", and
one for each frequent Portuguese word that the dictionary knows. The list has one name for each movement.
"""

from __future__ import annotations

import argparse
import pickle
import re
from pathlib import Path

import wordfreq
from candidates import Candidates, Dictionary, read_expressions
from corpus import Movements
from service_sentences import SLOT, SLOTS, templates

CACHE = Path.home() / ".cache/signbridge-avatar-signs"
LEAST_USES = 3
FREQUENT_WORDS = 30_000
BETWEEN_US = re.compile(r"1S_.+_2S|2S_.+_1S")


def of_service(movements: Movements) -> set[int]:
    signs = {sign for _, translation in templates() for sign in SLOT.sub(" ", translation).split()}
    signs |= {sign for words in SLOTS.values() for word in words for sign in word.signs.split()}
    return {movement for sign in signs if (movement := movements[sign]) is not None}


def needed(data: dict, movements: Movements) -> set[int]:
    expressions = read_expressions(movements)
    chosen = {movement for movement, uses in data["uses"].items() if uses >= LEAST_USES}
    chosen |= of_service(movements) | {movement for signs in expressions.values() for movement in signs}
    chosen |= {movement for name, movement in movements.of_name.items() if BETWEEN_US.fullmatch(name)}
    candidates = Candidates(data["tables"], Dictionary(movements, data["uses"], data["names"]), expressions)
    for word in wordfreq.top_n_list("pt", FREQUENT_WORDS):
        options = [option.movement for option in candidates.of_word(word)]
        if options and chosen.isdisjoint(options):
            chosen.add(options[0])
    return chosen


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--lexicon", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    args = parser.parse_args()
    movements = Movements.load(CACHE)
    with open(args.lexicon, "rb") as file:
        data = pickle.load(file)  # written by prepare_translation.py on this machine
    names = Dictionary(movements, data["uses"], data["names"]).names
    chosen = sorted(names[movement] for movement in needed(data, movements))
    args.out.write_text("".join(f"{name}\n" for name in chosen), encoding="utf-8")
    print(f"{len(chosen)} movements")


if __name__ == "__main__":
    main()
