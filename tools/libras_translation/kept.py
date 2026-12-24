"""Words that a translation should not drop: the ones people nearly always say with a sign, or spell.

"A farmácia fecha às 22h" is of no use without "fecha", and it loses nothing without "a". What people did tells the two
apart: they often leave out articles, prepositions and "estar", and nearly never "fecha".

A sign often says two words, as in "tomar banho", and the count takes one of them for left out. So a word has to be common
to be dropped easily, and `SAID` are the common ones that a sentence is not the same without.
"""

from __future__ import annotations

import collections
from collections.abc import Iterable, Sequence

import numpy as np
import wordfreq
from candidates import FEATURES, LONGEST_PHRASE, SLOTS
from dataset import Vocabulary
from word_forms import lemma

MOST_DROPPED = 0.2
MOST_DROPPED_OF_RARER = 0.4
COMMON = 5.0  # 100 times in a million words, in wordfreq's scale
SAID = {
    "sim", "dor", "conta", "mão", "mãos", "pé", "boca", "olhos", "cabelo", "porta", "pegar", "colocar", "tirar", "levar",
    "acabar", "chegou", "chega", "veio", "sentir", "educação",
}  # fmt: skip
ENOUGH = 5  # sentences with the word; below that its other forms count as much as itself
Seen = dict[str, tuple[int, int]]  # word: (sentences where nothing said it, sentences)


def count(examples: Iterable[Sequence], features: np.ndarray, vocabulary: Vocabulary) -> Seen:
    """`examples` and `features` as `prepare_translation.py` writes them. Each sign says one word, the likeliest one: NÓS
    says "nós", and then nothing says "somos"."""
    words = [""] + list(vocabulary.words)
    size = FEATURES.index("phrase length")
    dropped, seen = collections.Counter(), collections.Counter()
    for ids, _, _, kinds, wanted, _ in examples:
        said = np.zeros(len(ids) + LONGEST_PHRASE + 2, bool)
        for picks in wanted:
            place, slot = divmod(picks[0], SLOTS)
            length = max(1, round(int(features[kinds[place], slot, size]) / 255 * LONGEST_PHRASE))
            said[place : place + length] = True
        for word, here in zip(ids, said[1:]):
            seen[word] += 1
            dropped[word] += not here
    return {words[word]: (dropped[word], many) for word, many in seen.items() if word}


def droppable(words: Iterable[str], seen: Seen) -> set[str]:
    """The words, of those, that people leave out too often to insist on them."""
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
        if word not in SAID and (dropped + ENOUGH * usual) / (many + ENOUGH) > limit:
            out.add(word)
    return out
