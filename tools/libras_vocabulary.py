"""One list of signs for both directions: the recogniser calls a sign by the name the 3D avatar gives it.

The avatar's names are the keys of ``signs`` in ``models/avatar-signs/signs.json``; ``words.tsv`` says which
Portuguese words and expressions each one stands for. A recording labelled with a sign name, or with a Portuguese
sentence, therefore becomes training data without a conversion table.
"""

from __future__ import annotations

import json
from functools import lru_cache
from pathlib import Path

from uece_sentences import pseudo_glosses

AVATAR = Path(__file__).resolve().parents[1] / "models" / "avatar-signs"
JOINED = Path(__file__).with_name("joined_sign_names.json")
TEXTS = Path(__file__).with_name("sign_names.tsv")
PRIORITY = Path(__file__).with_name("sign_priority.txt")  # signs to record, the most useful in customer service first
MOVEMENTS = Path(__file__).with_name("movement_names.txt")
# Words of the first corpus that are not the avatar's sign for that word: "não sei" is a sign of its own, and
# "crédito", only seen in "cartão de crédito", is the avatar's DINHEIRO.
SEPARATE = frozenset({"SEI", "CREDITO"})


@lru_cache(maxsize=1)
def avatar_signs() -> dict[str, str]:
    """Every sign name, and the name used for its movement.

    PAGAR and PAGO are one movement, which no camera can tell apart, so they are one sign for the recogniser. Its name is
    the one in ``movement_names.txt``, otherwise the first in the recording list, otherwise one that has a text, otherwise
    one that ``one_name`` joins to a sign with a text, otherwise the shortest one.

    ``movement_names.txt`` is for the movements with several names that have a text, because the Signbank has another sign
    for some of them: the avatar does the same for GORILA and MACACO, so its movement is MACACO, and GORILA is a sign
    that only the Signbank shows.
    """
    names = (name for file in (MOVEMENTS, PRIORITY) for name in file.read_text(encoding="utf-8").split())
    order = {name: i for i, name in enumerate(dict.fromkeys(names))}
    texts = names_of_signs()
    movements: dict[tuple[int, ...], list[str]] = {}
    for name, place in json.loads((AVATAR / "signs.json").read_text(encoding="utf-8"))["signs"].items():
        movements.setdefault(tuple(place), []).append(name)
    return {
        name: min(names, key=lambda n: (order.get(n, len(order)), n not in texts, one_name(n) not in texts, len(n), n))
        for names in movements.values() for name in names
    }


@lru_cache(maxsize=1)
def avatar_words() -> dict[str, str]:
    """Portuguese word or expression, in capitals and with or without accents, to sign name."""
    lines = (AVATAR / "words.tsv").read_text(encoding="utf-8").splitlines()
    return dict(line.split("\t") for line in lines)


@lru_cache(maxsize=1)
def _joined_names() -> dict[str, str]:
    return json.loads(JOINED.read_text(encoding="utf-8"))


def one_name(sign: str) -> str:
    """ALUNO, ALUNA and ALUNOS look the same to the camera when their movements are alike: the most used name stands for all.

    ``joined_sign_names.json`` has forms of one word whose movements a network found alike, reviewed by hand.
    """
    return _joined_names().get(sign, sign)


@lru_cache(maxsize=1)
def names_of_signs() -> dict[str, tuple[str, str]]:
    """Portuguese, as written inside a sentence, and English text of every sign."""
    lines = TEXTS.read_text(encoding="utf-8").splitlines()
    return {gloss: (pt, en) for gloss, pt, en in (line.split("\t") for line in lines)}


def label_glosses(label: str) -> tuple[str, ...]:
    """Signs of a recording. A label that is a sign name is that one sign; anything else is Portuguese."""
    signs, words = avatar_signs(), avatar_words()
    if label in signs:
        return (signs[label],)
    tokens = pseudo_glosses(label)
    names = [words.get(token, token) for token in tokens]
    return tuple(token if token in SEPARATE else signs.get(name, name) for token, name in zip(tokens, names))
