"""Says what people write in other words, the ones the corpus has a sign for.

"Dá para parcelar?" asks "pode parcelar?", "num sei" is "não sei", "das 8 às 18" is "das 8 até 18", and "na quinta às 19h" is
a Thursday, not the fifth of something. `PortugueseRewording.cs` follows the same rules; both read `portuguese-tokens.tsv`.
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
TAGS = {"né", "ne", "hein"}  # "é aqui, né?" asks the same as "é aqui?"
THINGS = {"um", "uma", "uns", "umas"}
THE_THINGS = {"o", "a", "os", "as", "meu", "minha", "meus", "minhas", "seu", "sua", "seus", "suas", "nosso", "nossa"}
FOUND = {
    "achei": "encontrei", "achou": "encontrou", "achar": "encontrar", "achamos": "encontramos", "acharam": "encontraram",
    "acho": "encontro", "achando": "encontrando",
}  # fmt: skip
BEING = {"estou", "está", "estamos", "estão", "estava", "estavam"}
OPINIONS = {"absurdo", "pouco", "máximo", "delícia", "saco", "horror", "bom", "boa", "ótimo", "ótima", "lindo", "linda"}
AFTER_THING = END | {
    "de", "do", "da", "dos", "das", "em", "no", "na", "nos", "nas", "que", "para", "com", "e", "ou", "por", "aqui", "ali", "lá",
    "hoje", "ontem", "agora", "dele", "dela", "perto", "embaixo", "debaixo", "dentro", "quando", "depois",
}  # fmt: skip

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

AFTER_HARDLY = {
    "consigo", "consegue", "conseguem", "consegui", "conseguiu", "conseguia", "conseguiam", "posso", "pode", "podem", "podia",
    "podiam", "pude", "sei", "sabe", "sabem", "sabia", "vejo", "vê", "via", "enxergo", "enxerga", "ouço", "ouve", "ouvia",
    "escuto", "escuta", "conheço", "conhece", "conhecia", "falo", "fala", "come", "comeu", "comi", "dormi", "dormiu", "anda",
    "respira", "lembro", "entendo", "entende", "entendi",
}  # fmt: skip
FEELING = {
    "passando", "passar", "passou", "passei", "passa", "passo", "estou", "está", "muito", "tão", "sinto", "sente", "sentindo",
    "sentiu", "senti", "de", "do", "o", "um", "por", "faz", "fez", "fazer", "dormi", "dormiu", "durmo", "ficou", "fiquei", "que",
}  # fmt: skip  "passando mal"
WILL_BE = {"vou": "estou", "vai": "está", "vamos": "estamos", "vão": "estão"}
WANTS = {"estou": "quero", "está": "quer", "estamos": "queremos", "estão": "querem", "estava": "queria", "estavam": "queriam"}
HAS_BEEN = {
    "estado": {"tenho": "estou", "tem": "está", "temos": "estamos", "têm": "estão"},
    "sido": {"tenho": "sou", "tem": "é", "temos": "somos", "têm": "são"},
}
AFTER_ABSENT = END | {"hoje", "agora"}
NOT_WHO = {"e", "ou", "mas", "que", "se", "porque", "como", "quando", "ainda", "já", "também"}
WHOSE_PARENTS = {"os", "dos", "aos", "pelos", "meus", "teus", "seus", "nossos"}
HAS_TO = {
    "tem": "precisa", "tenho": "preciso", "temos": "precisamos", "têm": "precisam", "tinha": "precisava", "tive": "precisei",
    "teve": "precisou", "tiveram": "precisaram", "terá": "precisará", "teria": "precisaria", "ter": "precisar", "tiver": "precisar",
}  # fmt: skip

SHORT_DAYS = {
    "seg": "segunda", "ter": "terça", "qua": "quarta", "qui": "quinta", "sex": "sexta", "sab": "sábado", "sáb": "sábado",
    "dom": "domingo",
}  # fmt: skip
WEEKDAYS = {"segunda", "terça", "quarta", "quinta", "sexta"}
DAYS = WEEKDAYS | {"feira", "sábado", "domingo"}
NEXT = {"ano": "próximo", "mês": "próximo", "semana": "próxima", "sábado": "próximo", "domingo": "próximo"}
NEXT |= dict.fromkeys(WEEKDAYS, "próxima")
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
MONTHS = (
    "janeiro", "fevereiro", "março", "abril", "maio", "junho", "julho", "agosto", "setembro", "outubro", "novembro",
    "dezembro",
)  # fmt: skip
UNITS = {"hora", "horas", "minuto", "minutos", "dia", "dias", "mês", "meses", "ano", "anos", "real", "reais", "feira"}
TIMES = (["às"], ["à"], ["passada"], ["que", "vem"], ["de", "manhã"], ["de", "tarde"], ["de", "noite"])


def reword(words: list[str]) -> list[str]:
    for rule in RULES:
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
        out += [instead[0].capitalize(), *instead[1:]] if instead and words[at][0].isupper() else instead
        at += size
    return out


def _word(plain: Sequence[str], at: int) -> str:
    return plain[at] if 0 <= at < len(plain) else ""


def _spoken(plain: Sequence[str], at: int) -> Change | None:
    """ "De 8 em 8 horas" is "a cada 8 horas", "a gente" is "nós", "num sei" is "não sei", "mal consigo" is "quase não consigo",
    "me vê um café" is "me dá um café", and "pois não" offers help, or says yes."""
    word, after, third, fourth = (_word(plain, at + i) for i in range(4))
    if word == "de" and third == "em" and after == fourth and after[0].isdigit():
        return 4, ["a", "cada", after]
    if word == "a" and after == "gente":
        return 2, ["nós"]
    if word == "a" and after == "pé":
        return 2, ["caminhando"]
    if word == "num" and after in AFTER_NUM:
        return 1, ["não"]
    if word == "mal" and after in AFTER_HARDLY and _word(plain, at - 1) not in FEELING:
        return 1, ["quase", "não"]
    if word == "me" and after == "vê" and (third in THINGS | THE_THINGS | {"mais", "outro", "outra"} or third[:1].isdigit()):
        return 2, ["me", "dá"]
    if word == "pois" and after == "não" and third in END and _word(plain, at - 1) in (END if third == "?" else {"", ".", "!"}):
        return 2, ["posso", "ajudar"] if third == "?" else ["sim"]
    return (1, ["espera"]) if word == "pera" and after in AFTER_PERA else None


def _tag(plain: Sequence[str], at: int) -> Change | None:
    """ "É aqui, né?" and "não está aqui, está?" ask what comes before, and "volte amanhã, tá?" ends with an "ok?"."""
    word, after, third = (_word(plain, at + i) for i in range(3))
    if word == "," and third == "?" and after in {"viu", "está"}:
        return (3, []) if after == "viu" else (2, [] if "está" in _sentence_before(plain, at) else [",", "ok"])
    if word == "," and after in TAGS and third in END:
        return 2, []
    return (1, []) if word in TAGS and after in (END if word == "né" else {"?"}) and _word(plain, at - 1) not in END else None


def _found(plain: Sequence[str], at: int) -> Change | None:
    """ "Achei uma chave" finds it, and "achei o preço alto" is what somebody thinks. What one does not "acha" is lost."""
    if plain[at] not in FOUND:
        return None
    before = at - 1 - (plain[at] == "achando" and _word(plain, at - 1) in BEING)
    if plain[at] in {"acho", "achando"} and _word(plain, before) != "não":
        return None
    if _word(plain, at + 1) in THINGS:
        return None if _word(plain, at + 2) in OPINIONS else (1, [FOUND[plain[at]]])
    thing = at + 1
    while _word(plain, thing) in THE_THINGS:
        thing += 1
    found = thing > at + 1 and _word(plain, thing) not in AFTER_THING and _word(plain, thing + 1) in AFTER_THING
    return (1, [FOUND[plain[at]]]) if found else None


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


def _will_be(plain: Sequence[str], at: int) -> Change | None:
    """ "Vou estar em casa amanhã" is "estou em casa amanhã", and "vou estar enviando" is "vou enviar". But "estou com" is
    also "tenho", and "vou estar com vocês" is not."""
    if plain[at] not in WILL_BE or _word(plain, at + 1) != "estar" or _word(plain, at + 2) == "com":
        return None
    doing = _word(plain, at + 2)
    if doing.endswith(("ando", "endo", "indo")):
        return 3, [plain[at], doing[:-3] + "r"]
    return 2, [WILL_BE[plain[at]]]


def _absent(plain: Sequence[str], at: int) -> Change | None:
    """ "O gerente não está hoje" is "o gerente não está aqui hoje"; "mas não está" and "não, ele não está" answer something."""
    if plain[at] not in {"está", "estão", "estava", "estavam"} or _word(plain, at - 1) != "não":
        return None
    who, after = _word(plain, at - 2), _word(plain, at + 1)
    if not who.isalpha() or who in NOT_WHO or "não" in _sentence_before(plain, at - 1):
        return None
    return (1, [plain[at], "aqui"]) if after in AFTER_ABSENT or list(plain[at + 1 : at + 3]) == ["no", "momento"] else None


def _sentence_before(plain: Sequence[str], at: int) -> Sequence[str]:
    start = next((i + 1 for i in range(at - 1, -1, -1) if plain[i] in {".", "!", "?"}), 0)
    return plain[start:at]


def _parents(plain: Sequence[str], at: int) -> Change | None:
    """ "Meus pais" are two people, PAI MÃE. "Meu pais" lacks an accent, and "dia dos pais" has a sign of its own."""
    parents = plain[at] == "pais" and _word(plain, at - 1) in WHOSE_PARENTS and _word(plain, at - 2) != "dia"
    return (1, ["pai", "mãe"]) if parents else None


def _next(plain: Sequence[str], at: int) -> Change | None:
    """ "No ano que vem" is "no próximo ano"; "o ônibus que vem" is not the next one."""
    weekend = plain[at] in {"fim", "final"} and list(plain[at + 1 : at + 3]) == ["de", "semana"]
    size = 3 if weekend else 2 if _word(plain, at + 1) == "feira" else 1
    which = "próximo" if weekend else NEXT.get(plain[at])
    if which is None or list(plain[at + size : at + size + 2]) != ["que", "vem"]:
        return None
    return size + 2, [which, *plain[at : at + size]]


def _wants(plain: Sequence[str], at: int) -> Change | None:
    """ "Não estou a fim" is "não quero", and "está a fim de sair?" is "quer sair?"."""
    if plain[at] not in WANTS or [_word(plain, at + 1), _word(plain, at + 2)] != ["a", "fim"]:
        return None
    if _word(plain, at + 3) != "de":
        return 3, [WANTS[plain[at]]]
    return (4, [WANTS[plain[at]]]) if _acts(plain, at + 4) else None


def _has_been(plain: Sequence[str], at: int) -> Change | None:
    """ "Ela tem estado ocupada" is "ela está ocupada"; "o país tem estado de emergência" has something."""
    being = HAS_BEEN.get(_word(plain, at + 1), {}).get(plain[at])
    after = _word(plain, at + 2)
    return (2, [being]) if being and after not in END | {"de", "do", "da"} else None


def _has_to(plain: Sequence[str], at: int) -> Change | None:
    """ "Tem que pagar" and "tem de pagar" are "precisa pagar"; "o que tem de comer?" asks what there is."""
    link = _word(plain, at + 1)
    has_to = link == "que" or (link == "de" and _word(plain, at - 1) != "que")
    return (2, [HAS_TO[plain[at]]]) if plain[at] in HAS_TO and has_to and _acts(plain, at + 2) else None


def _short_day(plain: Sequence[str], at: int) -> Change | None:
    """ "Seg a sex" is "segunda a sexta"; "ter" alone is a verb."""
    known = DAYS | set(SHORT_DAYS)
    beside = (_word(plain, at + 1) in JOINING and _word(plain, at + 2) in known) or (
        _word(plain, at - 1) in JOINING and _word(plain, at - 2) in known
    )
    return (1, [SHORT_DAYS[plain[at]]]) if plain[at] in SHORT_DAYS and beside else None


def _until(plain: Sequence[str], at: int) -> Change | None:
    """ "Das 8 às 18", "de 2 a 3 dias" and "de segunda a sexta" go until something; "dia 5 às 10" and "2 a 1" do not."""
    if plain[at] not in {"a", "à", "às", "ao"}:
        return None
    left, right = at - 1, at + 1 + (_word(plain, at + 1) == "dia")
    while left > 0 and plain[left] in UNITS:
        left -= 1
    first, last, before = _word(plain, left), _word(plain, right), _word(plain, left - 1)
    if first[:1].isdigit() and last[:1].isdigit():
        if plain[at] == "às":
            until = before in {"das", "da", "de"} or plain[at - 1] in {"hora", "horas", "minutos"}
        else:
            until = int(first) < int(last) and before != "por"
    else:
        until = any(first in names and last in names for names in (DAYS, MONTHS))
    return (1, ["até"]) if until else None


RULES = (
    _spoken, _tag, _found, _possible, _will_be, _absent, _parents, _next, _wants, _has_been, _has_to, _short_day, _until,
)  # fmt: skip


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
