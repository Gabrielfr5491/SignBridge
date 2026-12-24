"""What a translation can never leave out: numbers, names, words without a sign, negations and the question word.

Each one is a set of picks, and the translation has to have one of them. In VLibrasBD people keep 97% of the negations and
95 to 99% of the question words. `shoulds` are the other words that people nearly always sign: a translation without one of
them is only used when no better one is found. `LibrasMusts.cs` follows the same rules.
"""

from __future__ import annotations

import re
from collections.abc import Callable, Container, Sequence
from itertools import pairwise

from candidates import CLEAR, FEATURES, LONGEST_PHRASE, SLOTS, TWICE, Option, grade, words_of
from dataset import Row
from rewording import BEING, DAYS, MONTHS
from sentence_parts import is_condition, parts
from verbs import CLITICS, LACKING, people, way_of

NEGATIVE_WORDS = {
    "não", "nunca", "jamais", "nem", "sem", "nada", "ninguém", "nenhum", "nenhuma", "nenhuns", "nenhumas",
}  # fmt: skip
BEFORE_A_LETTER = {
    "tamanho", "bloco", "sala", "setor", "portão", "fila", "torre", "ala", "guichê", "vitamina", "hepatite", "plano", "letra",
    "turma", "plataforma", "tipo", "categoria", "opção", "classe", "grupo", "anexo", "quadra", "lote",
}  # fmt: skip
ALWAYS_ASK = {"qual", "quais", "quem", "onde", "aonde", "quanto", "quanta", "quantos", "quantas"}
ASK_AT_THE_START = {"quando", "como", "porque"}
AFTER_WHAT = {"hora", "horas", "dia", "dias"}  # "que horas são" asks even without a question mark, and "que bom" does not
I_DO = {"faço", "devo", "posso", "preciso", "tenho", "trago", "levo", "digo", "falo"}  # "o que eu faço"
TIMES = {"hoje", "amanhã", "agora", *DAYS, *MONTHS}
JOINING = {"SE", "QUANDO", "ATÉ"}
BEFORE_TIMES = {"o", "a", "os", "as", "ao", "à", "às", "dia"}
IN_THE_FUTURE = re.compile(r"\w+[aei]r(em|mos)?|for(em)?")  # "quando chegar", "quando ele for"
GOING = {"vou", "vai", "vamos", "vão", "ia", "iam"}
GO = {"vou", "vai", "vamos", "vão", "vá", "ir"}
PLACES = {
    "ao", "à", "aos", "às", "para", "com", "lá", "aí", "ali", "aqui", "embora", "hoje", "amanhã", "agora", "sozinho", "sozinha",
}  # fmt: skip
HAVING = {
    "tem", "têm", "tenho", "temos", "tinha", "tinham", "tive", "teve", "tivemos", "tiveram", "terá", "terão", "teria", "ter",
    "tenha", "tenham", "tiver", "tiverem", "tivesse", "há", "havia", "houve", "haverá", "haver", "haja", "houver", "existe",
    "existem", "existia", "existir", "possui", "possuem", "possuo", "possuir",
}  # fmt: skip
COMMANDS = {"e": ("AR",), "a": ("ER", "IR")}
BEFORE_A_COMMAND = {"por", "favor", ",", "não", "então", "agora"}
BETWEEN = {*CLITICS, "se", "mais"}  # between "não" and what it denies: "não vou mais voltar"
SOMEWHERE = {
    "em", "no", "na", "nos", "nas", "num", "numa", "neste", "nesta", "nesse", "nessa", "naquele", "naquela", "aqui", "aí", "ali",
    "lá", "dentro", "fora", "perto", "longe",
}  # fmt: skip  "não está em casa"
NEGATIVE_SIGN = re.compile(r"(NÃO|NUNCA|JAMAIS|NEM|SEM|NADA|NINGUÉM|NENHUM|NENHUMA|AINDA_NÃO|DE_NADA)($|[_&(])")
PROOFS = [(FEATURES.index(name), FEATURES.index(name + " seen")) for name in ("form", "lemma")]
PHRASE = FEATURES.index("phrase")
OF_USE = [FEATURES.index(name) for name in ("form", "lemma")]
OF_WORD = [*OF_USE, FEATURES.index("same name"), FEATURES.index("same lemma")]
SEEN = grade(0.02)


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
            if not denies(option.name) or (at and (denied or _is_proven(option)))
        ]
        for at, of_word in enumerate(options)
    ]


def without_invented_speaker(words: Sequence[str], options: list[list[Option]]) -> list[list[Option]]:
    """People leave "eu" out, and the network puts EU back: "estou com fome" is EU FOME. But "respire fundo" is a command."""
    is_command = _is_command([word.lower() for word in words], options)
    return [[option for option in options[0] if not is_command or option.name != "EU"], *options[1:]]


def _is_command(words: Sequence[str], options: list[list[Option]]) -> bool:
    """Whether the first word is a verb that ends like a command: "respire" of RESPIRAR, "coma" of COMER."""
    first = next((at for at, word in enumerate(words) if word not in BEFORE_A_COMMAND), len(words) - 1)
    start, end = words[first][:-1].upper(), words[first][-1]
    return any(option.name in {start + verb for verb in COMMANDS.get(end, ())} for option in options[first + 1])


def _is_proven(option: Option) -> bool:
    of_word = any(_reaches(option, [share], CLEAR) and _reaches(option, [seen], TWICE) for share, seen in PROOFS)
    return of_word or _reaches(option, [PHRASE], CLEAR)


def _reaches(option: Option, features: Sequence[int], least: float) -> bool:
    """Compared as bytes, which is how the server has them."""
    return round(max(option.features[i] for i in features) * 255) >= round(least * 255)


def fullest(words: Sequence[str], options: list[list[Option]]) -> list[list[Option]]:
    """Of the signs of each verb, the ones that also say what is around it: NÃO_TOCAR for "não toque", and 2S_AVISAR_1S for
    "me avise", when people use them. They sign the plain verb half of the times, but then something else says the rest."""
    plain = [word.lower() for word in words]
    out = [options[0], *(_directed(plain, at, signs) for at, signs in enumerate(options[1:]))]
    for at, word in enumerate(plain):
        verb = _denied_verb(plain, at) if word == "não" and not _is_tag(plain, at) else at
        if verb == at:
            continue
        if not _is_lack(plain, verb):
            for place in range(at + 1, verb + 2):
                out[place] = [option for option in out[place] if option.name != LACKING]
        negative = [option for option in out[verb + 1] if option.name.startswith("NÃO_")]
        if any(_reaches(option, OF_USE, SEEN) for option in negative) and not _is_state(plain, verb):
            out[at + 1] = [option for option in out[at + 1] if option.name != "NÃO"]
            out[verb + 1] = [option for option in out[verb + 1] if option in negative or words_of(option) > 1]
            _deny_nothing_else(plain, verb, out)
    return out


def _is_state(words: Sequence[str], at: int) -> bool:
    """ "Não estou cansado" is CANSADO NÃO, and "não estou em casa" has NÃO_ESTAR."""
    after = next((word for word in words[at + 1 :] if word not in BETWEEN), ".")
    return words[at] in BEING and after[0].isalnum() and after not in SOMEWHERE


def _deny_nothing_else(words: Sequence[str], verb: int, options: list[list[Option]]) -> None:
    """After NÃO_DEVER, "não devia mentir" has MENTIR and not NÃO_MENTIR."""
    for at in range(verb + 1, len(words)):
        if words[at] in NEGATIVE_WORDS or not words[at][0].isalnum():
            break
        said = {option.verb for option in options[at + 1] if option.verb >= 0 and not option.name.startswith("NÃO_")}
        options[at + 1] = [one for one in options[at + 1] if not (one.name.startswith("NÃO_") and one.verb in said)]


def _denied_verb(words: Sequence[str], at: int) -> int:
    """The place of what the "não" at `at` denies: "toque" in "não me toque", and "achando" in "não estou achando", because
    there people nearly always sign NÃO_ENCONTRAR. The place of the "não" itself when nothing comes after it."""
    after = [i for i in range(at + 1, len(words)) if words[i] not in BETWEEN]
    first, then = (words[i] for i in (after + [at, at])[:2])
    helps = (first in BEING and then.endswith("ndo")) or (first in GOING and then.endswith("r"))
    return after[helps] if after else at


def _is_lack(words: Sequence[str], at: int) -> bool:
    """Whether "não" and the word at `at` say that something is not there: "não tem", "não há", "não estou com febre", "não,
    ...". People sign NÃO_TER for 9 in 10 of the first ones, and nearly never before the other verbs."""
    return words[at] in HAVING or not words[at][0].isalnum() or (words[at] in BEING and words[at + 1 : at + 2] == ["com"])


def _directed(words: Sequence[str], at: int, signs: list[Option]) -> list[Option]:
    verbs = {option.verb for option in directed(words, at, signs)}
    return [
        option
        for option in signs
        if option.verb not in verbs or way_of(option.name) or option.name.startswith("NÃO_")
    ]


def directed(words: Sequence[str], at: int, signs: Sequence[Option | None]) -> list[Option]:
    """The signs that go from who does it to who receives it, when the sentence says both and people use them for the word."""
    known = [(option, way[1]) for option in signs if option and option.verb >= 0 and (way := way_of(option.name))]
    doer, receiver = people(words, at) if known else ("", "")
    if not doer or not receiver or doer == receiver:
        return []
    return [option for option, end in known if end == receiver and _reaches(option, OF_USE, SEEN)]


def musts(words: Sequence[str], found: Sequence[Row]) -> list[frozenset[int]]:
    """`found` has a row for no word and one for each word; a pick is `place * SLOTS + slot`."""
    plain = [word.lower() for word in words]
    out = []
    for at, word in enumerate(plain, 1):
        itself = set() if found[at].itself is None else {at * SLOTS + found[at].itself}
        if word[0].isdigit() and word != "1":  # CÉDULA says "nota de 50", but not how much
            out.append(itself)
        elif word == "1" or (len(word) > 1 and word.isalpha() and word != "não" and not any(found[at].options)):
            out.append(itself | _around(found, at))
        elif len(word) == 1 and at > 1 and plain[at - 2] in BEFORE_A_LETTER and (word not in "aàeéo" or words[at - 1] in "AEO"):
            letter = {at * SLOTS + slot for slot, option in enumerate(found[at].options) if option and option.name == word.upper()}
            out.append(itself | letter)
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
    """`droppable` are the words that people often leave out (`kept.py`). So is what comes after ", não". They also leave out
    most of the "se", but not the ones of a condition, "se doer, me avise", most of the "até", but not "até as 18 horas", and
    most of the "vai", but not "vai lá". A word whose sign depends on the words around always has to be said, and one sign
    says two words: ANO&IDADE is all of "anos de idade". `musts` has the rule of the "não"."""
    plain = [word.lower() for word in words]
    end = next((at for at, word in enumerate(plain) if word == "não" and _is_tag(plain, at)), len(words))
    out = []
    for at, word in enumerate(words[:end], 1):
        if _joins(plain, at - 1):
            own = {at * SLOTS + slot for slot, option in enumerate(found[at].options) if option and option.name in JOINING}
            out += [frozenset(own)] if own else []
        elif word.isalpha() and plain[at - 1] != "não" and any(found[at].options):
            of_verb = directed(plain, at - 1, found[at].options)
            if word.lower() in droppable and found[at].itself is not None and not of_verb and not _goes(plain, at - 1):
                continue
            known = {slot: option for slot, option in enumerate(found[at].options) if option}
            clear = {slot for slot, option in known.items() if option in of_verb or _says(option)}
            slots = (clear or set(known)) | {found[at].itself} - {None}
            out.append(frozenset({at * SLOTS + slot for slot in slots} | _around(found, at) | _of_other_words(plain, found, at)))
    return out


def _says(option: Option) -> bool:
    """Whether a sign says the word it is offered for, and not only a word near it."""
    return _reaches(option, OF_WORD, CLEAR) or (_reaches(option, [PHRASE], CLEAR) and not option.apart & 1)


def _of_other_words(words: Sequence[str], found: Sequence[Row], at: int) -> set[int]:
    """The usual sign of that word, picked for another one. The same word twice has two signs."""
    options = found[at].options
    usual = next((option for option in options if option and _says(option)), options[0])
    return {
        place * SLOTS + slot
        for place, row in enumerate(found)
        if not place or words[place - 1] != words[at - 1]
        for slot, option in enumerate(row.options)
        if usual and option and option.movement == usual.movement
    }


def _goes(words: Sequence[str], at: int) -> bool:
    """ "Vai lá" and "vamos!" go somewhere; "vai chover" does not."""
    after = words[at + 1] if at + 1 < len(words) else ""
    return words[at] in GO and (after in PLACES or not after[:1].isalnum())


def _joins(words: Sequence[str], at: int) -> bool:
    """Whether "se", "quando" or "até" is there to say when: "se doer", "quando chegar", "até sexta"."""
    after = words[at + 1 : at + 4]
    if words[at] == "quando":
        return any(IN_THE_FUTURE.fullmatch(word) for word in after)
    if words[at] == "até":
        time = next((word for word in after if word not in BEFORE_TIMES), "")
        return time[:1].isdigit() or time in TIMES
    return is_condition(words, at)


def _around(found: Sequence[Row], at: int, only: Callable[[str], bool] = lambda name: True) -> set[int]:
    """The expressions of several words that include that one: "de nada" says "nada"."""
    return {
        place * SLOTS + slot
        for place in range(max(1, at - LONGEST_PHRASE + 1), at + 1)
        for slot, option in enumerate(found[place].options)
        if option and words_of(option) > 1 and place + words_of(option) > at and only(option.name)
        if not option.apart >> (at - place) & 1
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
