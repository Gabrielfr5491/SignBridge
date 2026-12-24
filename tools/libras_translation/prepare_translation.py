"""Reads VLibrasBD once and writes everything `train_translation.py` needs.

    python tools/libras_translation/prepare_translation.py --corpus gloss.csv --out DIR

The candidates of a training sentence come from tables that never saw it: with its own table, a word that appears once would
always point at the right sign, and the network would learn to trust words nobody knows.
"""

from __future__ import annotations

import argparse
import collections
import multiprocessing
import pickle
import time
from pathlib import Path

import numpy as np
from candidates import (
    LONGEST, LONGEST_PHRASE, SLOTS, Candidates, Dictionary, learn_tables, normal, read_expressions, signed_apart,
)  # fmt: skip
from corpus import Movements, Pair, fold_of, for_test, read
from dataset import Vocabulary, grams, rows, shape, targets
from kept import said_words
from senses import read_senses
from service_sentences import sentences
from text_tokens import tokens

FOLDS = 5
HELD_BACK = 3000  # sentences of the training half that only choose when to stop
KINDS = ("government", "other", "conversation", "service")
SOME_GOVERNMENT = 3  # one in three of those sentences is enough to see which words people leave out
CACHE = Path.home() / ".cache/signbridge-avatar-signs"
SPELLED_WORDS = Path(__file__).resolve().parents[1] / "spelled_words.txt"
FIRST_NAMES = """
Ana João Maria Pedro José Carla Paulo Bruno Letícia Gabriel Camila Rafael Beatriz Lucas Mariana Felipe Juliana Antônio
Francisca Carlos Marcos Luíza Fernanda Sônia Rita Tiago Vitória Larissa Edson Cláudia
""".split()

shared: dict = {}


def names_to_spell() -> list[str]:
    lines = (line.split("#")[0].strip() for line in SPELLED_WORDS.read_text(encoding="utf-8").splitlines())
    return [line.capitalize() for line in lines if line.isalpha() and 3 <= len(line) <= 12] + FIRST_NAMES * 12


def tables_without(fold: int | None):
    return learn_tables([row for row, home in zip(shared["rows"], shared["folds"]) if home != fold])


def encode(job: tuple[int | None, list[str]]):
    """The sentences of a fold (or the test and the service ones) with the tables of the others."""
    fold, parts = job
    movements, vocabulary = shared["movements"], shared["vocabulary"]
    tables = tables_without(fold)
    dictionary, senses = Dictionary(movements, shared["uses"], shared["names"]), read_senses(movements, LONGEST_PHRASE)
    candidates = Candidates(tables, dictionary, read_expressions(movements), senses=senses)
    kinds: dict[bytes, int] = {}
    ids, features, out = [], [], collections.defaultdict(list)
    lost, seen, dropped = collections.Counter(), collections.Counter(), collections.Counter()
    for part in parts:
        for pair, home in shared[part]:
            if home != fold:
                continue
            text = tokens(pair.text)[:LONGEST]
            if not text:
                continue
            found = rows(text, candidates, vocabulary.signs)
            wanted = targets(text, found, [(sign, movements[sign]) for sign in pair.signs])
            lost[part, "all"] += len(pair.signs)
            lost[part, "lost"] += len(pair.signs) - len(wanted)
            if part == "train" and (not pair.government or fold_of(pair.text, SOME_GOVERNMENT) == 0):
                for word, said in zip(map(normal, text), said_words(text, pair.signs, found, wanted)):
                    seen[word] += 1
                    dropped[word] += not said
            # half of one of our sentences would teach the network to leave words out
            if not wanted or (part == "service" and len(wanted) < len(pair.signs)):
                lost[part, "left out"] += 1
                continue
            at = []
            for one in found:
                key = one.ids.tobytes() + one.features.tobytes()
                if key not in kinds:
                    kinds[key] = len(ids)
                    ids.append(one.ids)
                    features.append(one.features)
                at.append(kinds[key])
            word_ids = np.array([vocabulary.words.get(normal(word), 0) for word in text], np.int32)
            shapes = np.array([shape(word, i) for i, word in enumerate(text)], np.int8)
            letters = np.array([grams(normal(word)) for word in text], np.int16)
            out[part].append((word_ids, letters, shapes, np.array(at, np.int32), wanted, KINDS.index(shared["kind"](pair))))
    return dict(out), np.array(ids), np.array(features), (lost, seen, dropped), tables if fold is None else None


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--corpus", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--processes", type=int, default=3)
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    start = time.time()

    movements = Movements.load(CACHE)
    pairs = read(args.corpus)
    train = [pair for pair in pairs if not for_test(pair.text)]
    test = [pair for pair in pairs if for_test(pair.text)]
    order = np.random.default_rng(1).permutation(len(train))
    held = {int(i) for i in order[:HELD_BACK]}
    shared["rows"] = [
        (
            [normal(word) for word in tokens(pair.text)],
            [m for m in (movements[sign] for sign in pair.signs if not sign.isdigit()) if m is not None],
        )
        for pair in train
    ]
    shared["folds"] = [fold_of(pair.text, FOLDS) for pair in train]
    shared["movements"] = movements
    shared["uses"] = collections.Counter(sign for _, signs in shared["rows"] for sign in signs)
    used = collections.defaultdict(collections.Counter)
    for pair in train:
        for sign in pair.signs:
            if (movement := movements[sign]) is not None:
                used[movement][sign] += 1
    shared["names"] = {movement: names.most_common(1)[0][0] for movement, names in used.items()}
    service = [Pair(text, tuple(signs.split()), False) for text, signs in sentences(1, names_to_spell(), each=14)]
    shared["service"] = [(pair, None) for pair in service]
    shared["test"] = [(pair, None) for pair in test]
    shared["train"] = [(p, home) for i, (p, home) in enumerate(zip(train, shared["folds"])) if i not in held]
    shared["dev"] = [(train[i], shared["folds"][i]) for i in sorted(held)]
    ours = {pair.text for pair in service}
    shared["kind"] = lambda pair: "service" if pair.text in ours and not pair.government else pair.kind
    shared["vocabulary"] = Vocabulary.of(
        [tokens(pair.text) for pair in train] + [tokens(pair.text) for pair in service], shared["uses"]
    )
    print(f"{len(train)} sentences to train, {len(test)} to test, {len(service)} of service, {time.time() - start:.0f} s")

    jobs = [(None, ["test", "service"])] + [(fold, ["train", "dev"]) for fold in range(FOLDS)]
    merged, ids, features, total = collections.defaultdict(list), [], [], 0
    lost, seen, dropped = collections.Counter(), collections.Counter(), collections.Counter()
    tables = None
    with multiprocessing.get_context("fork").Pool(args.processes, maxtasksperchild=1) as pool:
        for part, part_ids, part_features, counts, part_tables in pool.imap_unordered(encode, jobs, chunksize=1):
            for name, examples in part.items():
                merged[name] += [(w, g, s, at + total, wanted, kind) for w, g, s, at, wanted, kind in examples]
            ids.append(part_ids)
            features.append(part_features)
            total += len(part_ids)
            for whole, piece in zip((lost, seen, dropped), counts):
                whole.update(piece)
            tables = part_tables or tables
            print(f"{', '.join(part)}: {len(part_ids)} kinds of word, {time.time() - start:.0f} s", flush=True)
    for name in ("train", "dev", "test", "service"):
        print(
            f"{name}: {len(merged[name])} and {lost[name, 'left out']} left out, "
            f"{lost[name, 'lost'] / lost[name, 'all']:.1%} of the signs cannot be picked"
        )
    tables.apart = signed_apart(shared["rows"], tables)  # only the rules use it, and not the network
    vocabulary, features = shared["vocabulary"], np.concatenate(features)
    with open(args.out / "examples.pkl", "wb") as file:
        pickle.dump(dict(merged) | {"ids": np.concatenate(ids), "features": features}, file)
    with open(args.out / "lexicon.pkl", "wb") as file:
        pickle.dump(
            {"tables": tables, "uses": shared["uses"], "names": shared["names"], "vocabulary": vocabulary,
             "seen": {word: (dropped[word], many) for word, many in seen.items() if word in vocabulary.words},
             "texts": {"test": [(pair.text, pair.signs, pair.kind) for pair in test]}},
            file,
        )  # fmt: skip
    print(f"{len(vocabulary.words)} words, {len(vocabulary.signs)} signs, {total} rows of {SLOTS}")


if __name__ == "__main__":
    main()
