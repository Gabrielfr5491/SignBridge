"""Sentences as the numbers the network reads: words, their letters, their candidates and, to train, the signs people chose."""

from __future__ import annotations

import collections
import functools
from collections.abc import Container, Sequence
from dataclasses import dataclass

import numpy as np
from candidates import FEATURES, LONGEST, SLOTS, Candidates, Option, normal
from text_tokens import fold

NO_SIGN, RARE_SIGN, ITSELF = 0, 1, 2  # ids of signs; the ones people used often start at 3
BUCKETS = 1 << 13
GRAMS = 16
SPELLED, NUMERAL = 1, 2


@dataclass(frozen=True)
class Vocabulary:
    words: dict[str, int]
    signs: dict[int, int]

    @classmethod
    def of(cls, sentences: Sequence[list[str]], uses: collections.Counter, least: int = 3) -> Vocabulary:
        seen = collections.Counter(normal(word) for sentence in sentences for word in sentence if not word[0].isdigit())
        words = [word for word, count in seen.most_common() if count >= least]
        signs = [sign for sign, count in uses.most_common() if count >= least]
        return cls({word: i + 1 for i, word in enumerate(words)}, {sign: i + 3 for i, sign in enumerate(signs)})


def fnv1a(text: str) -> int:
    value = 2166136261
    for byte in text.encode():
        value = ((value ^ byte) * 16777619) & 0xFFFFFFFF
    return value


@functools.lru_cache(200_000)
def grams(word: str) -> tuple[int, ...]:
    """Pieces of 3 to 5 letters, so that a word never seen looks like its relatives."""
    text = f"<{'0' if word[0].isdigit() else word}>"
    pieces = [text[i : i + size] for size in (3, 4, 5) for i in range(len(text) - size + 1)][:GRAMS]
    return tuple(1 + fnv1a(piece) % (BUCKETS - 1) for piece in pieces) + (0,) * (GRAMS - len(pieces))


def shape(token: str, at: int) -> int:
    if token[0].isdigit():
        return 4
    if not token.isalpha():
        return 5
    if len(token) > 1 and token.isupper():
        return 3
    return (2 if at else 1) if token[0].isupper() else 0


@dataclass
class Row:
    """What the network reads about one position: sign ids, features (0 to 255), and what each slot stands for."""

    ids: np.ndarray
    features: np.ndarray
    options: list[Option | None]
    itself: int | None  # the slot of the word itself


def row(options: Sequence[Option], itself: int, signs: dict[int, int]) -> Row:
    ids = np.zeros(SLOTS, np.int32)
    features = np.zeros((SLOTS, len(FEATURES)), np.uint8)
    for slot, option in enumerate(options[: SLOTS - 1]):
        ids[slot] = signs.get(option.movement, RARE_SIGN)
        features[slot] = np.round(np.array(option.features) * 255)
    kept: list[Option | None] = [*options[: SLOTS - 1]] + [None] * (SLOTS - len(options[: SLOTS - 1]))
    if not itself:
        return Row(ids, features, kept, None)
    slot = min(len(options), SLOTS - 1)
    ids[slot] = ITSELF
    features[slot] = 0
    features[slot, FEATURES.index("itself")] = 255
    features[slot, FEATURES.index("form seen")] = 255 if itself == NUMERAL else 0
    return Row(ids, features, kept, slot)


def rows(tokens: Sequence[str], candidates: Candidates, signs: dict[int, int]) -> list[Row]:
    """One row for no word and one for each word of the sentence."""
    return rows_of(tokens, candidates.of_sentence(tokens), signs, candidates.with_sense(tokens))


def rows_of(
    tokens: Sequence[str], options: list[list[Option]], signs: dict[int, int], with_sense: Container[int] = ()
) -> list[Row]:
    """`with_sense` are the places, counted from 1, that have to be said with one of the signs they have."""
    of_words = [
        row(found, 0 if at in with_sense else itself(token), signs)
        for at, (token, found) in enumerate(zip(tokens, options[1:]), 1)
    ]
    return [row(options[0], 0, signs), *of_words]


def itself(token: str) -> int:
    """What picking the word itself does: a number is signed (also "um" and "uma", as 1), another word is spelled. "Não" is
    never spelled, even when the sign of its verb already denies it and it has none left."""
    if token[0].isdigit() or token.lower() in {"um", "uma"}:
        return NUMERAL
    return SPELLED if token.isalpha() and token.lower() != "não" else 0


def targets(tokens: Sequence[str], found: list[Row], translation: Sequence[tuple[str, int | None]]) -> list[list[int]]:
    """For each sign people chose, the places of the sentence it can be picked from, the most likely one first.

    A sign no word can stand for is left out. `translation` holds the name and the movement of each sign.
    """
    plain = ["1" if token.lower() in {"um", "uma"} else fold(token).upper() for token in tokens]
    out: list[list[int]] = []
    used: set[int] = set()
    last = 0
    for name, movement in translation:
        word = fold(name.split("&")[0]).upper()
        places = []
        for at, one in enumerate(found):
            if at and one.itself is not None and plain[at - 1] == word and (name.isdigit() or movement is None):
                places.append((at, one.itself, 1.0))
            if not name.isdigit() and movement is not None:
                places += [
                    (at, slot, max(option.features[0], option.features[2], option.features[11]))
                    for slot, option in enumerate(one.options)
                    if option and option.movement == movement
                ]
        if not places:
            continue
        free = [place for place in places if place[0] not in used] or places
        free.sort(key=lambda place: 0.1 * min(abs(place[0] - last - 1), 10) - 2 * place[2] + (0.5 if not place[0] else 0))
        out.append([at * SLOTS + slot for at, slot, _ in free])
        if free[0][0]:
            last = free[0][0]
            used.add(last)
    return out[:LONGEST]
