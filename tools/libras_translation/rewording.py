"""Says what people write in other words, the ones the corpus has a sign for.

"Dá para parcelar?" asks "pode parcelar?", "num sei" is "não sei", and "na quinta às 19h" is a Thursday, not the fifth of
something. `PortugueseRewording.cs` follows the same rules; both read `portuguese-tokens.tsv`.
"""

from __future__ import annotations

import re
from collections.abc import Callable, Sequence

Change = tuple[int, list[str]]  # how many words go away, and the ones that take their place
END = {"", ",", ".", "!", "?", ";", ":"}

AFTER_NUM = {
    "me", "te", "se", "lhe", "sei", "sabe", "sabia", "quero", "quer", "queria", "posso", "pode", "podia", "consigo", "consegue",
    "consegui", "conseguiu", "tenho", "tem", "tinha", "tive", "teve", "vou", "vai", "fui", "foi", "vi", "viu", "vem", "veio",
    "é", "era", "está", "estou", "estava", "precisa", "preciso", "gosto", "gosta", "gostei", "entendo", "entende", "entendi",
    "entendeu", "achei", "achou", "lembro", "lembra", "conheço", "conhece", "dá", "deu", "falo", "fala", "falei", "faço", "faz",
    "fiz", "fez", "funciona", "funcionou", "aceita", "aceito", "ouço", "ouvi", "ouviu", "escuto", "escutei", "vejo", "recebi",
    "recebeu", "chegou", "adianta", "importa", "paguei", "pagou",
}  # fmt: skip
AFTER_PERA = {"aí", "ai", "um", "só"}

# "dá para sair", "tem como sair" and who does it: "eu", "nós" or several people
POSSIBLE = {"dá": "pode", "dava": "podia", "daria": "poderia", "deu": "conseguiu", "der": "puder", "dar": "poder"}
WAY = {"tem": "pode", "tinha": "podia", "teria": "poderia"}
OF_PERSON = {
    "pode": ("posso", "podemos", "podem"),
    "podia": ("podia", "podíamos", "podiam"),
    "poderia": ("poderia", "poderíamos", "poderiam"),
    "conseguiu": ("consegui", "conseguimos", "conseguiram"),
    "puder": ("puder", "pudermos", "puderem"),
}
PEOPLE = {"eu": 0, "mim": 0, "nós": 1, "vocês": 2, "eles": 2, "elas": 2, "você": None, "ele": None, "ela": None}
GIVEN_TO = {"me", "te", "lhe", "nos"}  # "me dá para eu ver" asks for the thing
BEFORE_VERB = GIVEN_TO | {"se", "não"}
INFINITIVE = re.compile(r"\w+[aei]r|ir|pôr")
NOT_VERBS = {"qualquer", "mulher", "lugar", "celular", "par", "bar", "mar"}
AFTER_IMPOSSIBLE = END | {"mais", "não", "agora", "hoje", "amanhã"}

SHORT_DAYS = {
    "seg": "segunda", "ter": "terça", "qua": "quarta", "qui": "quinta", "sex": "sexta", "sab": "sábado", "sáb": "sábado",
    "dom": "domingo",
}  # fmt: skip
WEEKDAYS = {"segunda", "terça", "quarta", "quinta", "sexta"}
DAYS = WEEKDAYS | {"feira", "sábado", "domingo"}
JOINING = {"a", "à", "e", "ou", "até", ","}
BETWEEN_DAYS = {"a", "à", "as", "às", "na", "nas", "de"}
AFTER_DAY = END | {
    "a", "à", "às", "ao", "as", "o", "os", "de", "que", "passada", "eu", "você", "vocês", "ele", "ela", "eles", "elas", "nós",
    "não", "e", "ou", "até", "cedo", "também", "mesmo", "já", "só", "agora", "pela", "por", "para", "com", "sem", "no", "se",
    "tem", "teve", "vai", "vou", "vamos", "posso", "pode", "podemos", "é", "foi", "está", "estou", "estamos", "abre", "abrimos",
    "fecha", "fechamos", "funciona", "funcionamos", "atende", "atendemos", "chega", "volto", "trabalho", "tenho",
    "temos", "venho", "vem", "venha", "feriado",
}  # fmt: skip
ORDINAL = re.compile(r"(primeir|terceir|sétim|oitav|non|décim|últim)[oa]s?")
TIMES = (["às"], ["à"], ["passada"], ["que", "vem"], ["de", "manhã"], ["de", "tarde"], ["de", "noite"])


def reword(words: list[str]) -> list[str]:
    for rule in (_spoken, _possible, _short_day):
        words = _rewrite(words, rule)
    plain = [word.lower() for word in words]
    out = []
    for at, word in enumerate(words):
        out += [word, "feiras" if plain[at].endswith("s") else "feira"] if _is_weekday(plain, at) else [word]
    return out


def _rewrite(words: Sequence[str], rule: Callable[[Sequence[str], int], Change | None]) -> list[str]:
    plain = [word.lower() for word in words]
    out: list[str] = []
    at = 0
    while at < len(words):
        change = rule(plain, at)
        if change is None:
            out.append(words[at])
            at += 1
            continue
        size, instead = change
        out += [instead[0].capitalize(), *instead[1:]] if words[at][0].isupper() else instead
        at += size
    return out


def _word(plain: Sequence[str], at: int) -> str:
    return plain[at] if 0 <= at < len(plain) else ""


def _spoken(plain: Sequence[str], at: int) -> Change | None:
    """ "De 8 em 8 horas" is "a cada 8 horas", "a gente" is "nós", "num sei" is "não sei" and "pera aí" is "espera aí"."""
    word, after, third, fourth = (_word(plain, at + i) for i in range(4))
    if word == "de" and third == "em" and after == fourth and after[0].isdigit():
        return 4, ["a", "cada", after]
    if word == "a" and after == "gente":
        return 2, ["nós"]
    if word == "num" and after in AFTER_NUM:
        return 1, ["não"]
    return (1, ["espera"]) if word == "pera" and after in AFTER_PERA else None


def _possible(plain: Sequence[str], at: int) -> Change | None:
    """ "Dá para sair" and "tem como sair" are "pode sair", "não dá para eu sair" is "eu não posso sair", "não dá" is "não pode"."""
    no = ["não"] if plain[at] == "não" else []
    will = ["vai"] if _word(plain, at + len(no)) == "vai" and _word(plain, at + len(no) + 1) == "dar" else []
    verb = at + len(no) + len(will)
    if no and _word(plain, verb) == ("dar" if will else "dá") and _word(plain, verb + 1) in AFTER_IMPOSSIBLE:
        return verb + 1 - at, [*no, *will, "poder" if will else "pode"]
    link = _word(plain, verb + 1)
    can = (POSSIBLE if link == "para" else WAY if link == "como" else {}).get(_word(plain, verb))
    if can is None or (can == "poder" and not will) or _word(plain, at - 1) in GIVEN_TO:
        return None
    who = _word(plain, verb + 2)
    if who in PEOPLE and _acts(plain, verb + 3):
        person = PEOPLE[who]
        can = can if person is None or will else OF_PERSON[can][person]
        return verb + 3 - at, ["eu" if who == "mim" else who, *no, *will, can]
    return (verb + 2 - at, [*no, *will, can]) if _acts(plain, verb + 2) else None


def _acts(plain: Sequence[str], at: int) -> bool:
    """Whether a verb in the infinitive comes there: "sair", "me ajudar"."""
    word = _word(plain, at + (_word(plain, at) in BEFORE_VERB))
    return INFINITIVE.fullmatch(word) is not None and word not in NOT_VERBS


def _short_day(plain: Sequence[str], at: int) -> Change | None:
    """ "Seg a sex" is "segunda a sexta"; "ter" alone is a verb."""
    known = DAYS | set(SHORT_DAYS)
    beside = (_word(plain, at + 1) in JOINING and _word(plain, at + 2) in known) or (
        _word(plain, at - 1) in JOINING and _word(plain, at - 2) in known
    )
    return (1, [SHORT_DAYS[plain[at]]]) if plain[at] in SHORT_DAYS and beside else None


def _is_weekday(plain: Sequence[str], at: int) -> bool:
    """ "Na quinta às 19h" and "de segunda a sexta" are days; "a segunda via" and "a quinta vez" are not."""
    word, before, after = plain[at], _word(plain, at - 1), _word(plain, at + 1)
    if word.removesuffix("s") not in WEEKDAYS or after in {"feira", "feiras", "parte", "partes"}:
        return False
    if after == "de" and _word(plain, at + 2) == "final":
        return False
    if word == "terça" or _beside_a_day(plain, at, 1) or _beside_a_day(plain, at, -1):
        return True
    if (after.isalpha() and after not in AFTER_DAY) or ORDINAL.fullmatch(_word(plain, at + 2)):
        return False
    if before in {"a", "uma"}:
        return any(list(plain[at + 1 : at + 1 + len(time)]) == time for time in TIMES)
    return not word.endswith("s") or before in {"as", "às", "nas"}


def _beside_a_day(plain: Sequence[str], at: int, step: int) -> bool:
    """Whether the next day of a list is there: "segunda a sexta", "terça, quarta e na quinta"."""
    joined = False
    for _ in range(3):
        at += step
        word = _word(plain, at)
        if word.removesuffix("s") in DAYS:
            return joined
        if word not in JOINING | BETWEEN_DAYS:
            return False
        joined |= word in JOINING
    return False
