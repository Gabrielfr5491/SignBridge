"""Words that a translation should not drop: the ones people nearly always say with a sign, or spell.

"A farmácia fecha às 22h" is of no use without "fecha", and it loses nothing without "a". What people did tells the two
apart: they often leave out articles, prepositions and "estar", and nearly never "fecha".

A sign may say a word in a way that the count does not see, so a word has to be common to be dropped easily, and `SAID` are
the common ones that a sentence is not the same without.
"""

from __future__ import annotations

import collections
import functools
import re
from collections.abc import Container, Iterable, Sequence

import wordfreq
from candidates import LONGEST_PHRASE, SLOTS, normal, words_of
from dataset import Row
from text_tokens import fold
from word_forms import base_forms, lemma

MOST_DROPPED = 0.2
MOST_DROPPED_OF_RARER = 0.4
COMMON = 5.0  # 100 times in a million words, in wordfreq's scale
SAID = {
    "sim", "conta", "pé", "tirar", "levar", "acabar", "chegou", "chega", "veio", "vem", "volta", "liga", "sai", "leva", "levou",
    "tomar", "futuro", "fora", "cima",
}  # fmt: skip
ENOUGH = 5  # sentences with the word; below that its other forms count as much as itself
FEW = 20  # sentences with some form of the word; below that they do not tell whether people leave it out
Seen = dict[str, tuple[int, int]]  # word: (sentences where nothing said it, sentences)


def said_words(tokens: Sequence[str], signs: Sequence[str], found: Sequence[Row], wanted: Sequence[Sequence[int]]) -> list[bool]:
    """Whether people said each word. `found` and `wanted` come from `dataset.py`, for the `signs` they used.

    Each sign says one word, the likeliest one: NÓS says "nós", and then nothing says "somos". It also says the words of its
    name, as ESCOVAR&DENTE and LAVAR_MÃO, which no single word can stand for."""
    said = [False] * (len(tokens) + LONGEST_PHRASE + 1)
    for picks in wanted:
        place, slot = divmod(picks[0], SLOTS)
        option = found[place].options[slot]
        size = max(1, words_of(option)) if option else 1
        said[place : place + size] = [True] * size
    names = {word for sign in signs for word in _words_in(sign)}
    return [here or not names.isdisjoint(_forms(normal(word))) for word, here in zip(tokens, said[1:])]


@functools.lru_cache(None)
def _words_in(sign: str) -> frozenset[str]:
    words = re.split(r"[_&]", re.sub(r"\([+-]\)", "", fold(sign).upper()))
    return frozenset(word for word in words if len(word) > 1)


@functools.lru_cache(None)
def _forms(word: str) -> frozenset[str]:
    return frozenset(fold(form).upper() for form in (word, *base_forms(word)))


def droppable(words: Iterable[str], seen: Seen, named: Container[str] = ()) -> set[str]:
    """The words, of those, that people leave out too often to insist on them. `named` are the ones with a sign of that very
    name, like "respire": few sentences are not enough to say that it can go."""
    of_lemma: dict[str, list[int]] = collections.defaultdict(lambda: [0, 0])
    for word, (dropped, many) in seen.items():
        of_lemma[lemma(word)][0] += dropped
        of_lemma[lemma(word)][1] += many
    out = set()
    for word in words:
        dropped, many = seen.get(word, (0, 0))
        others = of_lemma.get(lemma(word), (0, 0))
        usual = others[0] / others[1] if others[1] else 0.0
        limit = MOST_DROPPED if wordfreq.zipf_frequency(word, "pt") >= COMMON else MOST_DROPPED_OF_RARER
        if word in SAID or (word in named and others[1] < FEW):
            continue
        if (dropped + ENOUGH * usual) / (many + ENOUGH) > limit:
            out.add(word)
    return out
