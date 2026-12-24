"""Who does what to whom, read from the words around a verb.

Libras verbs such as AJUDAR and AVISAR move from who does it to who receives it, and in Portuguese the pronouns say who that
is: "me avise" and "eu te aviso" are two signs. The words around also tell "eu jogo" from "o jogo". `LibrasVerbs.cs` follows
the same rules.
"""

from __future__ import annotations

import re
from collections.abc import Sequence

from corpus import DIRECTION
from sentence_parts import OPENING, parts

SPEAKER, LISTENER, OTHER = "1", "2", "3"
CLITICS = {"me": SPEAKER, "nos": SPEAKER, "te": LISTENER, "lhe": LISTENER, "lhes": LISTENER}
SUBJECTS = {
    "eu": SPEAKER, "nós": SPEAKER, "você": LISTENER, "vocês": LISTENER, "senhor": LISTENER, "senhora": LISTENER,
    "senhores": LISTENER, "senhoras": LISTENER, "ele": OTHER, "ela": OTHER, "eles": OTHER, "elas": OTHER, "alguém": OTHER,
    "ninguém": OTHER, "quem": OTHER,
}  # fmt: skip
RECEIVERS = {
    "mim": SPEAKER, "nós": SPEAKER, "você": LISTENER, "vocês": LISTENER, "ele": OTHER, "ela": OTHER, "eles": OTHER, "elas": OTHER,
}  # fmt: skip
WITH = {"comigo": SPEAKER, "conosco": SPEAKER, "contigo": LISTENER}
TO = {"para", "a", "com", "de", "em"}
TITLES = {"senhor", "senhora", "senhores", "senhoras"}
ARTICLES = {"o", "a", "os", "as", "ao", "à", "aos", "às"}
LETS = {"deixa", "deixe", "deixem", "permita", "permite", "permitam"}  # in "deixe me ajudar", "me" is who helps
LIGHT = {"não", "já", "também", "só", "sempre", "nunca", "ainda", "mais", "hoje", "agora", "amanhã", "depois", "logo", "mesmo", "mesma"}
I_WILL = {
    "vou", "posso", "quero", "preciso", "devo", "consigo", "estou", "tenho", "queria", "gostaria", "vim", "fui", "tento",
    "pretendo", "prefiro", "irei", "vamos", "podemos", "queremos", "precisamos",
}  # fmt: skip
OTHERS_WILL = {
    "vai", "pode", "quer", "precisa", "deve", "consegue", "está", "tem", "poderia", "podia", "vão", "podem", "querem",
    "precisam", "devem", "conseguem", "estão", "têm", "poderiam", "podiam", "vem",
}  # fmt: skip
BEFORE_VERBS = {"não", "nunca", "sempre"}
AFTER_LIKE = {"o", "a", "os", "as", "um", "uma", "se", "no", "na", "em", "antes", "ele", "ela", "você"}  # "não como antes"
JOINING = {"que", "de", "para", "a"}  # "tem que pagar", "gostaria de pagar"
FARTHEST = 5  # words between the verb and who receives it: "manda o resultado do exame para mim"
BEFORE_NOUNS = {
    "o", "a", "os", "as", "um", "uma", "de", "do", "da", "dos", "das", "em", "no", "na", "com", "sem", "pelo", "pela", "meu",
    "minha", "seu", "sua", "nosso", "nossa", "muito", "muita", "algum", "alguma", "qualquer", "outro", "outra",
}  # fmt: skip
SMALL = {
    "não", "e", "ou", "mas", "pois", "porém", "entretanto", "contudo", "se", "que", "por", "pra", "pro", "pelos", "pelas", "uns",
    "umas", "num", "numa", "duma", "este", "esta", "estes", "estas", "esse", "essa", "esses", "essas", "isso", "isto", "aquilo",
    "nisso", "lá", "aí", "vos", "vou", "vai", "vamos", "vão", "irei", *TO, *ARTICLES, *CLITICS, *(BEFORE_NOUNS - {"sem"}),
}  # words that say little alone, and that often have a verb beside them
HELPED = re.compile(r"(r|ndo)$")  # what comes after "vou" and "estou"
IT = {"lo", "la", "los", "las"}  # "vê-lo" is "ver"
PARTICIPLE = re.compile(r"[ai]d[oa]s?$")  # "fui avisado" is the other way around
FIRST_PERSON = re.compile(r".(ei|[aei]mos)$|[^aeouáéóú]i$")  # "avisei", "pedi" and "avisamos", but not "vai"
SECOND_PERSON = re.compile(r".([ae]s|[aei]ste)$")  # "como te chamas"
NAME_SIGN = "NOME"
LACKING = "NÃO_TER"
BOTH_WAYS = "EMPRESTAR"  # "posso emprestar a caneta" asks for it, and also offers it


def people(words: Sequence[str], at: int) -> tuple[str, str]:
    """Who does it and who receives it, each one empty when the sentence does not say. `words` are in lower case."""
    start, end = next((part for part in parts(words) if part[0] <= at < part[1]), (at, at + 1))
    verb, before = words[at], words[at - 1] if at > start else ""
    if PARTICIPLE.search(verb):
        return "", ""
    if before == "me" and at - 2 >= start and words[at - 2] in LETS:
        return SPEAKER, ""
    receiver = _receiver(words, at, start, end)
    if HELPED.search(verb) or (at + 1 < end and words[at + 1] in IT):
        return _helped(words, at, start, receiver), receiver
    if before in BEFORE_NOUNS or before in I_WILL or before in OTHERS_WILL:  # "preciso de ajuda", "quero ajuda"
        return "", receiver
    return _doer(words, at, start, receiver), receiver


def _helped(words: Sequence[str], at: int, start: int, receiver: str) -> str:
    """Who does it in "vou avisar", "pode me avisar" and "você tem que avisar"; empty for "avisar" alone."""
    helper = next((i for i in range(at - 1, start - 1, -1) if words[i] in I_WILL or words[i] in OTHERS_WILL), -1)
    subject, first = _subject(words, at, start)
    if subject or helper < max(first, start):
        return subject
    return SPEAKER if words[helper] in I_WILL else _somebody(first < start, receiver)


def _doer(words: Sequence[str], at: int, start: int, receiver: str) -> str:
    subject, first = _subject(words, at, start)
    if subject:
        return subject
    if FIRST_PERSON.search(words[at]) or is_first_person(words, at):
        return SPEAKER
    if SECOND_PERSON.search(words[at]):
        return LISTENER
    return "" if words[at].endswith("o") else _somebody(first < start, receiver)


def _subject(words: Sequence[str], at: int, start: int) -> tuple[str, int]:
    """The pronoun that does it, and the place of the first word, to the left, that has nothing to do with the verb."""
    before = at - 1
    while before >= start:
        word = words[before]
        if word in SUBJECTS:
            return SUBJECTS[word], before
        if not (word in LIGHT or word in CLITICS or word in I_WILL or word in OTHERS_WILL or word in JOINING or word == "se"):
            break
        before -= 1
    return "", before


def _somebody(alone: bool, receiver: str) -> str:
    """Without a subject, "avise" and "pode me avisar" speak to the listener, and "ligou para você" of somebody else."""
    return LISTENER if alone and receiver != LISTENER else OTHER


def _receiver(words: Sequence[str], at: int, start: int, end: int) -> str:
    if at > start and words[at - 1] in CLITICS:
        return CLITICS[words[at - 1]]
    after = words[at + 1 : end]
    if after and after[0] in CLITICS and after[0] != "nos":
        return CLITICS[after[0]]
    if after and (after[0] in RECEIVERS or after[0] in IT):
        return RECEIVERS.get(after[0], OTHER)
    if len(after) > 1 and after[0] in ARTICLES and after[1] in TITLES:
        return LISTENER
    for i, word in enumerate(after[: FARTHEST + 1]):
        then = after[i + 1 : i + 3]
        if word in WITH:
            return WITH[word]
        if word in TO and then and then[0] in RECEIVERS:
            return RECEIVERS[then[0]]
        if (word in {"ao", "à", "aos", "às"} and then and then[0] in TITLES) or (
            word in TO and len(then) == 2 and then[0] in ARTICLES and then[1] in TITLES
        ):
            return LISTENER
    return ""


def is_first_person(words: Sequence[str], at: int) -> bool:
    """Whether a word such as "jogo" or "acordo" is a verb there: "eu também jogo", "já te acordo", "não jogo mais"."""
    word, before = words[at], at - 1
    if before < 0 or not may_be_first_person(word):
        return False
    if words[before] in {"me", "te", "lhe"}:  # "que te chamo", but not "conte me como"
        return before == 0 or _opens(words[before - 1]) or words[before - 1] in {"eu", "que"}
    while before > 0 and words[before] in LIGHT:
        before -= 1
    if words[before] == "eu":
        return True
    after = words[at + 1] if at + 1 < len(words) else ""
    if words[at - 1] not in BEFORE_VERBS or (word == "como" and after in AFTER_LIKE):
        return False
    return words[before] in LIGHT or (_opens(words[before]) and "eu" in words[:before])


def may_be_first_person(word: str) -> bool:
    return len(word) >= 4 and word.endswith("o") and not word.endswith(("ndo", "ado", "ido")) and word not in LIGHT


def _opens(word: str) -> bool:
    return word in LIGHT or word in OPENING or not word[0].isalnum()


def way_of(sign: str) -> tuple[str, str] | None:
    """Who the sign starts at and who it ends at. 1S_DO_QUE_3S is no verb, and has no way."""
    way = DIRECTION.fullmatch(sign)
    return (way[1][0], way[3][0]) if way and way[2].endswith("R") else None


def agrees(sign: str, doer: str, receiver: str) -> bool:
    """Whether the sign goes the way the sentence says. And "te chamo" is not "me chamo": it says nobody's name."""
    if sign == NAME_SIGN and receiver and receiver != doer:
        return False
    way = way_of(sign)
    if not way:
        return True
    starts, ends = way
    # The avatar has few signs that start at somebody else: for "ele me ajuda", one that starts at the listener also does.
    from_doer = not doer or BOTH_WAYS in sign or starts == doer or (doer == OTHER and starts == LISTENER)
    return from_doer and (not receiver or receiver == doer or ends == receiver)  # "nos encontramos" goes to the other one
