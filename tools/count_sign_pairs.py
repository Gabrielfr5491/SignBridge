"""Count which Libras signs usually follow each other, for LibrasSignContext on the server.

    python count_sign_pairs.py gloss.csv ../models/libras-signs.onnx ../models/libras-context.json.gz --version 2026.12.1

gloss.csv is VLibrasBD (UFPB/LAViD, https://data.mendeley.com/datasets/ryj88ckjww/2, CC BY-SA 4.0): about 127 thousand
Portuguese sentences with their signs, in the names of the VLibras avatar. Only counts leave this program, no sentence.
The file it writes keeps the licence of the corpus.

Those sentences come from news and public services, and nobody asks for a Pix or says good morning in them. The site is
for customer service, so half of the weight goes to the signs of the project's own lists for it, all alike.
"""

from __future__ import annotations

import argparse
import csv
import gzip
import json
import re
from collections import Counter, defaultdict
from pathlib import Path
from typing import Iterable, Sequence

from libras_vocabulary import avatar_signs, avatar_words, one_name

ATTRIBUTION = ("Counted in VLibrasBD, LAViD-UFPB, doi:10.17632/ryj88ckjww.2, CC BY-SA 4.0. This file has the same licence.")
NOTHING = ""  # in the place of a word that is not a sign of the list, such as a name that is spelled
SERVICE_TEXTS = ("sign_texts.json", "uece_sentence_texts.json", "example_sign_texts.json")
SERVICE_SHARE = 0.5


def signs_of(token: str, extra: frozenset[str] = frozenset()) -> list[str]:
    """The names of a token of the corpus: "1S_COMPRAR_3S" is COMPRAR and "NÃO_PODER" has two signs when it is not one."""
    signs, words = avatar_signs(), avatar_words()
    plain = token.split("&")[0]
    for name in (token, plain):
        if name in signs:
            return [one_name(signs[name])]
    stem = re.sub(r"^[123][SP]_(?=.)|(?<=.)_[123][SP]$", "", plain)
    for name in (stem, words.get(stem), words.get(stem.replace("_", " ")), words.get(plain)):
        if name in signs:
            return [one_name(signs[name])]
        if name in extra:
            return [one_name(name)]
    if stem.startswith("NÃO_"):
        return ["NÃO", *signs_of(stem[4:], extra)]
    return [one_name(stem) if stem.isalpha() and len(stem) > 1 else NOTHING]


def sentences(corpus: Path, extra: frozenset[str] = frozenset()) -> list[tuple[str, ...]]:
    """Every different sentence once, without punctuation and without the same sign twice in a row."""
    found = set()
    with corpus.open(encoding="utf-8", newline="") as file:
        for row in csv.DictReader(file):
            signs = [s for token in row["libras-gloss"].split() if not token.startswith("[") for s in signs_of(token, extra)]
            kept = tuple(s for i, s in enumerate(signs) if s == NOTHING or i == 0 or s != signs[i - 1])
            if any(kept):
                found.add(kept)
    return sorted(found)


def service_signs() -> frozenset[str]:
    folder = Path(__file__).parent
    return frozenset(one_name(sign) for name in SERVICE_TEXTS for sign in json.loads((folder / name).read_text(encoding="utf-8")))


def count(corpus: Iterable[Sequence[str]], signs: Sequence[str], service: frozenset[str] = frozenset()) -> dict[str, list]:
    """The arrays of LibrasSignContext. The last row is the edge of a sentence; a sign outside the list is only counted.

    ``service`` signs get as many sentences of one sign each as there are in the corpus, and half of all the places.
    """
    column = {sign: i for i, sign in enumerate(signs)}
    edge, other = len(signs), -1
    times, following = [0] * (edge + 1), defaultdict(Counter)
    for sentence in corpus:
        row = [edge, *(column.get(sign, other) for sign in sentence), edge]
        for sign in row[1:]:
            if sign != other:
                times[sign] += 1
        for sign, following_one in zip(row, row[1:]):
            if sign != other:
                following[sign][following_one] += 1
    if mine := [column[sign] for sign in signs if sign in service]:
        share = SERVICE_SHARE / (1 - SERVICE_SHARE) / len(mine)
        alone, everywhere = round(times[edge] * share), round(sum(times[:edge]) * share)
        for sign in mine:
            following[edge][sign] += alone
            following[sign][edge] += alone
            times[sign] += everywhere
        times[edge] += alone * len(mine)
    starts, following_signs, pairs = [0], [], []
    for sign in range(edge + 1):
        for following_one, seen in sorted(following[sign].items()):
            if following_one != other:
                following_signs.append(following_one)
                pairs.append(seen)
        starts.append(len(pairs))
    return {"signs": list(signs), "times": times, "totals": [sum(following[s].values()) for s in range(edge + 1)],
            "kinds": [len(following[s]) for s in range(edge + 1)], "starts": starts, "next": following_signs, "pairs": pairs}


def listed_signs(model: Path) -> list[str]:
    import onnx

    properties = {p.key: p.value for p in onnx.load(model, load_external_data=False).metadata_props}
    return [sign["gloss"] for sign in json.loads(properties["signbridge"])["signs"]]


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("corpus", type=Path)
    parser.add_argument("signs", type=Path, help="the published libras-signs.onnx, whose list of signs is used")
    parser.add_argument("output", type=Path)
    parser.add_argument("--version", required=True)
    args = parser.parse_args()
    signs = listed_signs(args.signs)
    found = sentences(args.corpus, frozenset(signs))
    counts = count(found, signs, service_signs())
    data = json.dumps({"version": args.version, "attribution": ATTRIBUTION, **counts}, ensure_ascii=False, separators=(",", ":"))
    args.output.write_bytes(gzip.compress(data.encode(), 9, mtime=0))
    print(f"{len(found)} sentences, {len(counts['pairs'])} pairs, {args.output.stat().st_size / 1e6:.1f} MB")


if __name__ == "__main__":
    main()
