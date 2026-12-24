"""The parts of a sentence: "não toque, está quente" has two, and what the first one denies is in the first one.

`SentenceParts.cs` follows the same rules.
"""

from __future__ import annotations

from collections.abc import Sequence

OPENING = {"porque", "mas", "pois", "então", "senão", "quando", "enquanto", "e", "ou"}  # they start a part of the sentence
UNTIL = {"desde", "até", "de", "para"}  # "desde quando" starts nothing
AFTER_IF = {
    "eu", "você", "vocês", "ele", "ela", "eles", "elas", "nós", "o", "a", "os", "as", "um", "uma", "meu", "minha", "seu", "sua",
    "alguém", "ninguém", "não", "já", "é", "está", "tem", "quer", "precisa", "pode", "vai", "dói", "for", "forem", "tiver",
    "tiverem", "estiver", "estiverem", "quiser", "quiserem", "puder", "puderem", "vier", "vierem", "der", "fizer", "souber",
    "houver", "precisar", "precisarem", "chover", "doer", "piorar", "melhorar", "demorar", "acontecer", "continuar", "faltar",
    "sobrar", "possível", "necessário",
}  # fmt: skip


def parts(words: Sequence[str]) -> list[tuple[int, int]]:
    """The parts (first, end) of the sentence: "não toque, está quente" has two, and what the first denies is in the first."""
    out, first = [], 0
    for i, word in enumerate(words):
        if not word[0].isalnum():
            out.append((first, i))
            first = i + 1
        elif i + 1 < len(words) and words[i + 1][0].isalnum() and not OPENING.issuperset(words[first:i]):
            if (word in OPENING and not (word == "quando" and words[i - 1] in UNTIL)) or is_condition(words, i):
                out.append((first, i))
                first = i
    return [part for part in [*out, (first, len(words))] if part[0] < part[1]]


def is_condition(words: Sequence[str], at: int) -> bool:
    """Whether that "se" is an "if": "se doer", "não sei se ele vem", but not "ela se cuida"."""
    return words[at] == "se" and at + 1 < len(words) and words[at + 1] in AFTER_IF
