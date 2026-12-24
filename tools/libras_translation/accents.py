"""Puts back the accents people leave out on a phone: "voce" is "você", and "esta" may be "está"."""

from __future__ import annotations

from collections.abc import Iterable, Sequence
from dataclasses import dataclass

import wordfreq
from text_tokens import fold

SURE = 5  # times more common than the word as it was written
RAREST = 1e-7


@dataclass(frozen=True)
class Accents:
    of: dict[str, tuple[str, bool]]  # word without accents: (the word, whether it is that one in any sentence)

    @classmethod
    def of_words(cls, words: Iterable[str]) -> Accents:
        best: dict[str, tuple[float, str]] = {}
        for word in words:
            plain = fold(word)
            if plain != word:
                best[plain] = max(best.get(plain, (RAREST, "")), (wordfreq.word_frequency(word, "pt"), word))
        out = {}
        for plain, (common, word) in best.items():
            as_written = wordfreq.word_frequency(plain, "pt")
            if word and common > as_written:
                out[plain] = (word, common > SURE * as_written)
        return cls(dict(sorted(out.items())))

    def restore(self, tokens: Sequence[str]) -> list[str]:
        """The words that surely lost an accent. When there is one, and no accent anywhere, the writer does not use them:
        then the other words become the more common one of the two. A name stays as it was written."""
        known = [None if _is_name(tokens, at) else self.of.get(token.lower()) for at, token in enumerate(tokens)]
        plain = any(found and found[1] for found in known) and all(fold(token) == token for token in tokens)
        return [
            _like(found[0], token) if found and (found[1] or plain) else token for token, found in zip(tokens, known)
        ]


def _is_name(tokens: Sequence[str], at: int) -> bool:
    """A capital letter in the middle of a sentence."""
    return at > 0 and tokens[at - 1].isalnum() and tokens[at][0].isupper() and not tokens[at].isupper()


def _like(word: str, token: str) -> str:
    return word.upper() if len(token) > 1 and token.isupper() else word.capitalize() if token[0].isupper() else word
