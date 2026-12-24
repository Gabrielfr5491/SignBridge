"""What a translation can never leave out: numbers, names, words without a sign, negations and the question word.

Each one is a set of picks, and the translation has to have one of them. In VLibrasBD people keep 97% of the negations and
95 to 99% of the question words. `shoulds` are the other words that people nearly always sign: a translation without one of
them is only used when no better one is found. `LibrasMusts.cs` follows the same rules.
"""

from __future__ import annotations

import re
from collections.abc import Callable, Container, Sequence
from itertools import pairwise

from candidates import FEATURES, LONGEST_PHRASE, SLOTS, Option, grade, words_of
from dataset import Row
from sentence_parts import is_condition, parts

NEGATIVE_WORDS = {
    "não", "nunca", "jamais", "nem", "sem", "nada", "ninguém", "nenhum", "nenhuma", "nenhuns", "nenhumas",
}  # fmt: skip
ALWAYS_ASK = {"qual", "quais", "quem", "onde", "aonde", "quanto", "quanta", "quantos", "quantas"}
ASK_AT_THE_START = {"quando", "como", "porque"}
AFTER_WHAT = {"hora", "horas", "dia", "dias"}  # "que horas são" asks even without a question mark, and "que bom" does not
I_DO = {"faço", "devo", "posso", "preciso", "tenho", "trago", "levo", "digo", "falo"}  # "o que eu faço"
IF_SIGN = "SE"
NEGATIVE_SIGN = re.compile(r"(NÃO|NUNCA|JAMAIS|NEM|SEM|NADA|NINGUÉM|NENHUM|NENHUMA|AINDA_NÃO|DE_NADA)($|[_&(])")
CLEAR = grade(0.1)  # people used the sign for that word at least one time in ten
PROOFS = [FEATURES.index(name) for name in ("form", "lemma", "phrase")]


def denies(name: str) -> bool:
    return NEGATIVE_SIGN.match(name) is not None


def without_invented_negations(words: Sequence[str], options: list[list[Option]]) -> list[list[Option]]:
    """Without a word that denies something, "bom" cannot become NÃO_BOM; "recusado" can still be NÃO_ACEITAR. And no word
    at all, the first list, never gives a negation."""
    denied = any(word.lower() in NEGATIVE_WORDS for word in words)
    return [
        [
            option
            for option in of_word
            if not denies(option.name) or (at and (denied or max(option.features[proof] for proof in PROOFS) >= CLEAR))
        ]
        for at, of_word in enumerate(options)
    ]


def musts(words: Sequence[str], found: Sequence[Row]) -> list[frozenset[int]]:
    """`found` has a row for no word and one for each word; a pick is `place * SLOTS + slot`."""
    plain = [word.lower() for word in words]
    out = []
    for at, word in enumerate(plain, 1):
        if word[0].isdigit() or (len(word) > 1 and word.isalpha() and not any(found[at].options)):
            out.append({at * SLOTS + found[at].itself} | _around(found, at))
    for at, first, end in denials(plain):
        negative = _around(found, at + 1, only=denies)
        for place in range(first + 1, end + 1):
            negative |= {place * SLOTS + slot for slot, one in enumerate(found[place].options) if one and denies(one.name)}
        out.append(negative)
    question = question_at(plain)
    if question:
        of_word = {at * SLOTS + slot for at in question for slot, option in enumerate(found[at].options) if option}
        out.append(of_word.union(*(_around(found, at) for at in question)))
    return [frozenset(picks) for picks in out if picks]


def shoulds(words: Sequence[str], found: Sequence[Row], droppable: Container[str]) -> list[frozenset[int]]:
    """`droppable` are the words that people often leave out (`kept.py`). So is what comes after ", não". People also leave
    out most of the "se", but not the ones of a condition: "se doer, me avise"."""
    plain = [word.lower() for word in words]
    end = next((at for at, word in enumerate(plain) if word == "não" and _is_tag(plain, at)), len(words))
    out = []
    for at, word in enumerate(words[:end], 1):
        if is_condition(plain, at - 1):
            own = {at * SLOTS + slot for slot, option in enumerate(found[at].options) if option and option.name == IF_SIGN}
            out += [frozenset(own)] if own else []
        elif word.isalpha() and any(found[at].options) and word.lower() not in droppable:
            slots = {slot for slot, option in enumerate(found[at].options) if option} | {found[at].itself} - {None}
            out.append(frozenset({at * SLOTS + slot for slot in slots} | _around(found, at)))
    return out


def _around(found: Sequence[Row], at: int, only: Callable[[str], bool] = lambda name: True) -> set[int]:
    """The expressions of several words that include that one: "de nada" says "nada"."""
    return {
        place * SLOTS + slot
        for place in range(max(1, at - LONGEST_PHRASE + 1), at + 1)
        for slot, option in enumerate(found[place].options)
        if option and words_of(option) > 1 and place + words_of(option) > at and only(option.name)
    }


def denials(words: Sequence[str]) -> list[tuple[int, int, int]]:
    """The word that denies something in each part of the sentence, and the words (first, end) whose sign can say so."""
    part_of = {i: part for part in parts(words) for i in range(*part)}
    found: list[int] = []
    for i, word in enumerate(words):
        if word not in NEGATIVE_WORDS or (word == "não" and _is_tag(words, i)) or (word == "nem" and found):
            continue
        # "Não quero nada" denies once.
        if word in {"não", "sem"} or not any(other >= part_of[i][0] for other in found):
            found.append(i)
    alone = [i for i in found if words[i] == "não" and part_of[i][1] == i + 1]
    found = [i for i in found if i not in alone] or alone[:1]  # "não, eu não vi" also denies once
    out = []
    for order, i in enumerate(found):
        start, end = part_of[i]
        follows = order > 0 and found[order - 1] >= start
        first = i if follows or words[i] == "sem" else max(start, i - 2)  # "quero não"
        out.append((i, first, min([end, i + 7] + found[order + 1 :])))
    return out


def _is_tag(words: Sequence[str], at: int) -> bool:
    """ "Você vai, não vai?" asks for a yes."""
    return at > 0 and words[at - 1] == "," and "?" in words[at + 1 : at + 3]


def question_at(words: Sequence[str]) -> tuple[int, ...]:
    """The places (counted from 1) of the word that asks: of one word, or of two in "o que" and "por que"."""
    cuts = [-1, *(i for i, word in enumerate(words) if not word[0].isalnum()), len(words)]
    spans = [(before + 1, cut) for before, cut in pairwise(cuts) if cut > before + 1]
    if words[-1] != "?":
        return _asks(words, *spans[0], marked=False) if spans else ()
    # "Perdi o documento, o que eu faço?" asks at the end, and "onde fica, por favor?" at the beginning.
    return next((found for span in reversed(spans) if (found := _asks(words, *span, marked=True))), ())


def _asks(words: Sequence[str], start: int, end: int, marked: bool) -> tuple[int, ...]:
    for i in range(start, end):
        if i > start + (words[start] in {"e", "mas"}) and not marked:
            break
        word, after, then = (words[at] if at < end else "" for at in (i, i + 1, i + 2))
        if word in ALWAYS_ASK:
            return (i + 1,)
        early = i <= start + 3
        if after == "que" and word in {"o", "por"} and (early or (then in {"eu", "nós"} and I_DO.intersection(words[i + 3 : i + 4]))):
            return i + 1, i + 2
        if word == "que" and i == start and (after != "tal" if marked else after in AFTER_WHAT):
            return (i + 1,)
        if word in ASK_AT_THE_START and early:
            return (i + 1,)
    return ()
