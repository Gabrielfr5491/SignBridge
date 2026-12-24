"""Words that a translation should not drop: the ones people nearly always say with a sign, or spell.

"A farmácia fecha às 22h" is of no use without "fecha", and it loses nothing without "a". What people did tells the two
apart: they often leave out articles, prepositions and "estar", and nearly never "fecha".
"""

from __future__ import annotations

import collections
from collections.abc import Iterable, Sequence

import numpy as np
from candidates import FEATURES, LONGEST_PHRASE, SLOTS, lemma
from dataset import Vocabulary

MOST_DROPPED = 0.15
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
        if (dropped + ENOUGH * usual) / (many + ENOUGH) > MOST_DROPPED:
            out.add(word)
    return out
