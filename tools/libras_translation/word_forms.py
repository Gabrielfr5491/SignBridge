"""The base form of a Portuguese word: "conversei" is a form of "conversar", and "velha" of "velho"."""

from __future__ import annotations

import functools
import re

import simplemma

PARTICIPLE = re.compile(r"(.{3,})([ai])d[oa]s?")
PAST = re.compile(r"(.{3,})(?:(a)(?:ram|vam?|ndo|sse|rei|rá)|(e)(?:ram|ndo|sse|rei|rá)|(i)(?:ram|ndo|sse|rei|rá|u)|(?:ei|ou))")
NO_PARTICIPLES = {"sacada", "sacadas"}  # a balcony is not something taken out


@functools.lru_cache(None)
def lemma(word: str) -> str:
    return simplemma.lemmatize(word, lang="pt").lower()


def infinitives(word: str) -> list[str]:
    """What the verb may be when the word can only be a form of one: "conversei", "desligada"."""
    if (found := PARTICIPLE.fullmatch(word)) and word not in NO_PARTICIPLES and lemma(word).endswith(("ado", "ido")):
        return [found[1] + "ar"] if found[2] == "a" else [found[1] + "er", found[1] + "ir"]
    if found := PAST.fullmatch(word):
        return [found[1] + (found[2] or found[3] or found[4] or "a") + "r"]
    return []


def base_forms(word: str) -> list[str]:
    return [lemma(word), *infinitives(word)]
