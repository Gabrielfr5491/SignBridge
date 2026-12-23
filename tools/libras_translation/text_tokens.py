"""Splits a Portuguese sentence into words, numbers and punctuation.

Money, hours, dates, percentages and written numbers get one form, the one VLibrasBD signs: "R$ 12,50" becomes
"12 reais e 50 centavos". `PortugueseTokens.cs` follows the same rules, and `tests/SignBridge.Tests/Fixtures/portuguese-tokens.tsv`
keeps the two together.
"""

from __future__ import annotations

import re
import unicodedata

UNITS = {"um": 1, "uma": 1, "dois": 2, "duas": 2, "tres": 3, "quatro": 4, "cinco": 5, "seis": 6, "sete": 7, "oito": 8, "nove": 9}
TEENS = {
    "dez": 10, "onze": 11, "doze": 12, "treze": 13, "quatorze": 14, "catorze": 14, "quinze": 15, "dezesseis": 16,
    "dezessete": 17, "dezoito": 18, "dezenove": 19,
}  # fmt: skip
TENS = {
    "vinte": 20, "trinta": 30, "quarenta": 40, "cinquenta": 50, "sessenta": 60, "setenta": 70, "oitenta": 80, "noventa": 90,
}  # fmt: skip
HUNDREDS = {"cem": 100, "cento": 100} | {
    stem + ending: 100 * (i + 2)
    for i, stem in enumerate(
        ("duzent", "trezent", "quatrocent", "quinhent", "seiscent", "setecent", "oitocent", "novecent")
    )
    for ending in ("os", "as")
}
MONTHS = (
    "janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro",
    "dezembro",
)  # fmt: skip
ORDINALS = ("primeir", "segund", "terceir", "quart", "quint", "sext", "sétim", "oitav", "non", "décim")
TOKEN = re.compile(r"[0-9]+|[^\W\d_]+|[?!.,;:]")


def fold(text: str) -> str:
    return "".join(c for c in unicodedata.normalize("NFD", text) if unicodedata.category(c) != "Mn")


def _money(match: re.Match) -> str:
    whole, cents = match[1].replace(".", ""), int((match[2] or "0").ljust(2, "0"))
    if cents and not int(whole):
        return f" {cents} centavos "
    return f" {whole} reais " + (f"e {cents} centavos " if cents else "")


def _date(match: re.Match) -> str:
    day, month = int(match[1]), int(match[2])
    if not (1 <= day <= 31 and 1 <= month <= 12):
        return match[0]
    return f"{day} de {MONTHS[month - 1]}" + (f" de {match[3]}" if match[3] else "")


def _clock(match: re.Match) -> str:
    hours, minutes = int(match[1]), int(match[2] or 0)
    if hours > 24 or minutes > 59:
        return match[0]
    return f" {hours} horas " + (f"{minutes} minutos " if minutes else "")


def _ordinal(match: re.Match) -> str:
    number = int(match[1])
    if not 1 <= number <= len(ORDINALS):
        return match[1] + " "
    return ORDINALS[number - 1] + ("a " if match[2] == "ª" else "o ")


def _digits(match: re.Match) -> str:
    return re.sub(r"[^0-9]", "", match[0])


RULES = (
    (re.compile(r"R\$\s*([0-9]{1,3}(?:\.[0-9]{3})+|[0-9]+)(?:,([0-9]{1,2}))?(?![0-9])"), _money),
    (re.compile(r"(?<![0-9/])([0-9]{1,2})/([0-9]{1,2})(?:/([0-9]{4}))?(?![0-9/])"), _date),
    (re.compile(r"(?<![0-9:])([0-9]{1,2}):([0-9]{2})(?:\s?[hH](?:oras?|rs?|s)?)?(?![\w:])"), _clock),
    (re.compile(r"(?<![0-9])([0-9]{1,2})\s?[hH](?:oras?|rs?|s)?(?:\s?([0-9]{2})(?:\s?min(?:utos?)?)?)?(?!\w)"), _clock),
    (re.compile(r"(?<![0-9.,-])[0-9]{3}\.[0-9]{3}\.[0-9]{3}-[0-9]{2}(?![0-9])"), _digits),
    (re.compile(r"(?<![0-9])[0-9]{4,5}-[0-9]{4}(?![0-9])"), _digits),
    (re.compile(r"(?<![0-9.])[0-9]{1,3}(?:\.[0-9]{3})+(?![0-9.]*[0-9])"), _digits),
    (re.compile(r"([0-9]),([0-9]+)(?![0-9])"), r"\1 vírgula \2"),
    (re.compile(r"(?<![0-9])([0-9]{1,2})\s?([ºª°])"), _ordinal),
    (re.compile(r"\s?%"), " porcento "),
)


def tokens(text: str) -> list[str]:
    text = unicodedata.normalize("NFC", text)
    for pattern, replacement in RULES:
        text = pattern.sub(replacement, text)
    return _join_numbers(TOKEN.findall(text))


def _join_numbers(words: list[str]) -> list[str]:
    """Written numbers as digits. A lone "um" or "uma" is usually an article and stays a word."""
    plain = [fold(word).lower() for word in words]
    out, start = [], 0
    while start < len(words):
        value, end = _number_at(plain, start)
        if end == start or (end == start + 1 and plain[start] in {"um", "uma"}):
            out.append(words[start])
            start += 1
        else:
            out.append(str(value))
            start = end
    return out


def _number_at(plain: list[str], start: int) -> tuple[int, int]:
    """(value, position after the number); the position is `start` when there is no number there."""
    thousands, value, size, at, end = 0, 0, None, start, start
    while at < len(plain):
        word = plain[at]
        if word == "e" and size is not None and at + 1 < len(plain) and _continues(plain[at + 1], size, thousands):
            at += 1
            word = plain[at]
        if word == "mil" and not thousands and size != "thousand":
            thousands, value, size = (value or 1) * 1000, 0, "thousand"
        elif _continues(word, size, thousands):
            value += _value(word)
            size = _size(word)
        else:
            break
        at += 1
        end = at
    return thousands + value, end


ORDER = {"unit": 0, "ten": 1, "hundred": 2, "thousand": 3, None: 4}


def _size(word: str) -> str | None:
    return "unit" if word in UNITS or word in TEENS else "ten" if word in TENS else "hundred" if word in HUNDREDS else None


def _value(word: str) -> int:
    return UNITS.get(word) or TEENS.get(word) or TENS.get(word) or HUNDREDS[word]


def _continues(word: str, size: str | None, thousands: int) -> bool:
    """Whether the word can come after a part of that size: 40 takes 5 but not 15, 100 takes 15."""
    mine = _size(word)
    if mine is None:
        return word == "mil" and not thousands and size is not None and size != "thousand"
    return ORDER[mine] < ORDER[size] and not (size == "ten" and word in TEENS)
