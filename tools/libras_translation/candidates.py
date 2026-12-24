"""Which signs each word of a sentence can stand for.

Four sources: how often people used the sign for that word in VLibrasBD (IBM model 1, by word form and by lemma), how often
they used it for a run of words ("com licença"), the names of the dictionary (MANGA is a candidate of "mangas"), and the
expressions of the counter in `expressions.txt`, which that corpus of government text hardly has.
"""

from __future__ import annotations

import collections
import copy
import functools
import math
import re
from collections.abc import Callable, Container, Iterable, Sequence
from dataclasses import dataclass, field
from pathlib import Path

import numpy as np
from corpus import DIRECTION, Movements
from senses import Run, Sense, senses_in
from text_tokens import fold
from verbs import LACKING, NAME_SIGN, SMALL, agrees, is_first_person, people, way_of
from word_forms import infinitives, lemma

SLOTS = 13  # 12 signs and the word itself, spelled
FEATURES = (
    "form", "form seen", "lemma", "lemma seen", "same name", "same lemma", "negative", "direction", "stronger", "sense",
    "use", "phrase", "phrase length", "itself",
)  # fmt: skip
NUMBER = "#"
LONGEST_PHRASE = 6
LONGEST = 60  # words read of a sentence
EXPRESSIONS = Path(__file__).resolve().parent / "expressions.txt"
RARE = 1.5  # times a sign was seen for a word; below that, one in seven was the right one
COMMANDS = {"e": ("AR",), "a": ("ER", "IR")}  # "respire" of RESPIRAR, "coma" of COMER
BEFORE_A_COMMAND = {"por", "favor", ",", "não", "então", "agora"}
Rows = Sequence[tuple[list[str], list[int]]]
Table = dict[object, list[tuple[int, float, float]]]


def normal(token: str) -> str:
    return NUMBER if token[0].isdigit() else token.lower()


@dataclass
class Tables:
    form: Table
    lemma: Table
    phrase: Table
    uses: collections.Counter = field(default_factory=collections.Counter)
    apart: dict[tuple[Run, int], int] = field(default_factory=dict)  # see `signed_apart`

    def only(self, available: Container[int]) -> Tables:
        kept = (
            {key: found for key, options in table.items() if (found := [option for option in options if option[0] in available])}
            for table in (self.form, self.lemma, self.phrase)
        )
        return Tables(*kept, self.uses, self.apart)


def learn_tables(rows: Rows) -> Tables:
    uses = collections.Counter(sign for _, signs in rows for sign in signs)
    form, aligned = align(rows, str)
    return Tables(form, align(rows, lemma)[0], phrases(rows, aligned), uses)


def align(rows: Rows, unit: Callable[[str], str], turns: int = 8) -> tuple[Table, np.ndarray]:
    """IBM model 1: the probability of each sign given the word it stands for; the key `None` is no word at all.

    Also returns, for each sign of the corpus, the position of its word in the sentence, or -1 for no word.
    """
    words: dict[str | None, int] = {None: 0}
    signs: dict[int, int] = {}
    word_at, sign_at, sizes = [], [], []
    for sentence, translation in rows:
        ids = [0] + [words.setdefault(unit(word), len(words)) for word in sentence[:LONGEST]]
        for sign in translation[:LONGEST]:
            word_at += ids
            sign_at += [signs.setdefault(sign, len(signs))] * len(ids)
            sizes.append(len(ids))
    word_at, sign_at, sizes = (np.array(x, np.int64) for x in (word_at, sign_at, sizes))
    starts = np.concatenate([[0], np.cumsum(sizes)[:-1]])
    slot_at = np.repeat(np.arange(len(sizes)), sizes)
    pairs, pair_at = np.unique(word_at * len(signs) + sign_at, return_inverse=True)
    pair_word = pairs // len(signs)
    chance = np.full(len(pairs), 1 / len(signs))
    for _ in range(turns):
        share = chance[pair_at]
        share /= np.bincount(slot_at, share, len(sizes))[slot_at]
        seen = np.bincount(pair_at, share, len(pairs))
        chance = seen / np.bincount(pair_word, seen, len(words))[pair_word]
    names, ids = list(words), list(signs)
    table: Table = collections.defaultdict(list)
    for i in np.flatnonzero((chance > 0.004) & (seen > 0.6)):
        table[names[pair_word[i]]].append((ids[pairs[i] % len(signs)], float(chance[i]), float(seen[i])))
    for options in table.values():
        options.sort(key=lambda option: -option[1])
    share = chance[pair_at]
    best = np.flatnonzero(share == np.maximum.reduceat(share, starts)[slot_at])
    slots, first = np.unique(slot_at[best], return_index=True)
    return dict(table), best[first] - starts[slots] - 1


def phrases(
    rows: Rows, aligned: np.ndarray, longest: int = 4, least: int = 3, sure: float = 0.4, gain: float = 0.2
) -> Table:
    """Runs of 2 to 4 words that say a sign much better than any part of them: "com licença", "não tem", "até logo"."""
    words: dict[str, int] = {}
    signs: dict[int, int] = {}
    text, sign_at, sign = [], [], []
    slot = 0
    for sentence, translation in rows:
        for one in translation[:LONGEST]:
            if aligned[slot] >= 0:
                sign_at.append(len(text) + aligned[slot])
                sign.append(signs.setdefault(one, len(signs)))
            slot += 1
        text += [words.setdefault(word, len(words) + 1) if word.isalpha() else 0 for word in sentence]
        text += [0] * longest
    text, sign_at, sign = (np.array(x, np.int64) for x in (text, sign_at, sign))
    names, ids = [None, *words], list(signs)
    known: dict[tuple[str, ...], dict[int, float]] = {}
    out: Table = {}
    run_at = text.copy()  # the id of the run that starts at each position, 0 when it meets the end or a number
    spelled: dict[int, tuple[str, ...]] = {i: (name,) for i, name in enumerate(names) if name}
    for size in range(1, longest + 1):
        if size > 1:
            following = np.concatenate([text[size - 1 :], np.zeros(size - 1, np.int64)])
            code = np.where((run_at > 0) & (following > 0), run_at * len(names) + following, 0)
            found, first, back, count = np.unique(code, return_index=True, return_inverse=True, return_counts=True)
            keep = np.where((count >= least) & (found > 0), np.cumsum((count >= least) & (found > 0)), 0)
            run_at = keep[back]
            spelled = {int(keep[i]): tuple(names[w] for w in text[first[i] : first[i] + size]) for i in np.flatnonzero(keep)}
        total = np.bincount(run_at, minlength=len(spelled) + 1)
        starts = (sign_at[:, None] - np.arange(size)).ravel()
        inside = np.unique(starts * len(ids) + np.repeat(sign, size))
        inside = inside[(inside >= 0) & (run_at[inside // len(ids)] > 0)]
        both, seen = np.unique(run_at[inside // len(ids)] * len(ids) + inside % len(ids), return_counts=True)
        chance = seen / total[both // len(ids)]
        for i in np.flatnonzero(chance >= 0.02):
            run, option = spelled[int(both[i] // len(ids))], ids[both[i] % len(ids)]
            known.setdefault(run, {})[option] = float(chance[i])
            if size == 1 or seen[i] < least or chance[i] < sure:
                continue
            shorter = max(known.get(part, {}).get(option, 0.0) for part in (run[1:], run[:-1], run[:1], run[-1:]))
            if chance[i] >= shorter + gain:
                out.setdefault(run, []).append((option, float(chance[i]), float(seen[i])))
    return {run: sorted(options, key=lambda option: -option[1])[:3] for run, options in out.items()}


def signed_apart(rows: Rows, tables: Tables) -> dict[tuple[Run, int], int]:
    """The words of the runs in `tables.phrase` that people sign by themselves next to the sign of the run, as bits. "Suco de
    laranja" is LARANJA&FRUTA because that tells the fruit from the color, and SUCO is signed too."""
    own = {word: {sign for sign, chance, _ in options if chance >= SURE} for word, options in tables.form.items() if word}
    many: collections.Counter = collections.Counter()
    alone: collections.Counter = collections.Counter()
    longest = max(map(len, tables.phrase), default=0)
    for words, translation in rows:
        signs = set(translation)
        for start in range(len(words)):
            for end in range(start + 2, min(start + longest, len(words)) + 1):
                run = tuple(words[start:end])
                for sign in {option[0] for option in tables.phrase.get(run, ())} & signs:
                    many[run, sign] += 1
                    mine = [own.get(word, set()) for word in run]
                    alone.update((run, sign, i) for i, one in enumerate(mine) if sign not in one and one & signs)
    out: dict[tuple[Run, int], int] = collections.defaultdict(int)
    for (run, sign, i), count in alone.items():
        if many[run, sign] > 1 and 2 * count >= many[run, sign]:
            out[run, sign] |= 1 << i
    return dict(out)


def grade(chance: float) -> float:
    """0.001 becomes 0 and 1 becomes 1."""
    return max(0.0, 1 + math.log10(chance) / 3) if chance else 0.0


def _much(count: float, full: float) -> float:
    return min(1.0, math.log1p(count) / full)


SURE = 0.1
CLEAR = grade(SURE)  # people used the sign for that word at least one time in ten
TWICE = _much(2, 6)  # the feature that says how many times
OF_WORD = [FEATURES.index(name) for name in ("form", "lemma", "same name", "same lemma")]


@dataclass(frozen=True)
class Option:
    movement: int
    name: str
    features: tuple[float, ...]
    verb: int = -1  # among the signs of one word, the same for AVISAR, NÃO_AVISAR and 1S_AVISAR_2S
    apart: int = 0  # of an expression, the words that have a sign of their own (`signed_apart`)


def words_of(option: Option) -> int:
    """How many words an expression has; 0 for the sign of a single word."""
    return round(option.features[FEATURES.index("phrase length")] * LONGEST_PHRASE)


def reaches(option: Option, features: Sequence[int], least: float) -> bool:
    """Whether one of those features has that much. Compared as bytes, which is how the server has them."""
    return round(max(option.features[at] for at in features) * 255) >= round(least * 255)


class Dictionary:
    """The names of the VLibras dictionary by the Portuguese word they start from."""

    def __init__(self, movements: Movements, uses: collections.Counter, names: dict[int, str]):
        self.movements, self.names = movements, dict(names)
        self.roots: dict[int, set[str]] = collections.defaultdict(set)
        self.by_word: dict[str, list[tuple[int, str]]] = collections.defaultdict(list)
        self.by_phrase: dict[tuple[str, ...], list[tuple[int, str]]] = collections.defaultdict(list)
        for name, movement in movements.of_name.items():
            if name.startswith("["):
                continue
            self.names.setdefault(movement, name)
            self.roots[movement].add(root_of(name))
            word = re.sub(r"\([+-]\)", "", name.split("&")[0])
            negative = word.startswith("NÃO_") and len(word) > 4
            word = word[4:] if negative else word
            directed = DIRECTION.fullmatch(word)
            word = directed[2] if directed else word
            if re.fullmatch(r"[^\W\d_]{2,}", word):
                self.by_word[word].append((movement, name))
            elif "_" in word and not negative and not directed and "(" not in name:
                parts = tuple(fold(part).lower() for part in word.split("_"))
                if 2 <= len(parts) <= LONGEST_PHRASE:
                    self.by_phrase[parts].append((movement, name))
        for options in self.by_word.values():
            options.sort(key=lambda option: (sum(_marks(option[1])), -uses[option[0]], len(option[1])))
        self.unaccented: dict[str, list[str]] = collections.defaultdict(list)
        for word in self.by_word:
            self.unaccented[fold(word)].append(word)

    def only(self, available: Container[int]) -> Dictionary:
        kept = copy.copy(self)
        for name in ("by_word", "by_phrase"):
            table = getattr(self, name)
            rest = {key: [entry for entry in entries if entry[0] in available] for key, entries in table.items()}
            setattr(kept, name, {key: entries for key, entries in rest.items() if entries})
        return kept

    def entries(self, word: str) -> Iterable[tuple[int, str]]:
        found = [word] if word in self.by_word else self.unaccented.get(fold(word), [])[:3]
        return (entry for one in found for entry in self.by_word.get(one, ())[:14])


def _marks(name: str) -> tuple[float, float, float, float]:
    """negative, direction (1 when it starts at the signer), stronger, sense"""
    directed = DIRECTION.search(name)
    return (
        float(name.startswith("NÃO_")),
        0.0 if not directed else 1.0 if directed[1] == "1S" else 0.5,
        float("(+)" in name),
        float("&" in name),
    )


def read_expressions(movements: Movements, path: Path = EXPRESSIONS) -> dict[Run, dict[int, str]]:
    """The movements of each expression, with the name that the list gives to each one."""
    out: dict[Run, dict[int, str]] = {}
    for line in path.read_text(encoding="utf-8").splitlines():
        expressions, signs = line.split("|")
        for expression in expressions.split("/"):
            known = out.setdefault(tuple(expression.split()), {})
            for sign in signs.split():
                known.setdefault(movements.of_name[sign], sign)
    return out


class Candidates:
    """`available` are the movements the avatar can make, when not all of them. `senses` are the words whose sign depends on
    the words around (`senses.py`)."""

    def __init__(
        self,
        tables: Tables,
        dictionary: Dictionary,
        expressions: dict[Run, dict[int, str]],
        available: Container[int] | None = None,
        senses: dict[Run, list[Sense]] | None = None,
    ):
        senses = senses or {}
        if available is not None:
            tables, dictionary = tables.only(available), dictionary.only(available)
            expressions = {run: kept for run, signs in expressions.items() if (kept := {m: signs[m] for m in signs if m in available})}
            senses = {run: kept for run, known in senses.items() if (kept := [one for one in known if one.movement in available])}
        self.tables, self.dictionary, self.expressions, self.senses = tables, dictionary, expressions, senses
        self.of_word = functools.lru_cache(None)(self._of_word)
        self.of_first_person = functools.lru_cache(None)(self._of_first_person)
        self.verb_of = functools.lru_cache(None)(self._verb_of)
        self.of_nothing = [
            self._option(movement, "", {0: grade(chance), 1: _much(seen, 6)}, sense=False)
            for movement, chance, seen in tables.form.get(None, [])[: SLOTS - 1]
        ]

    def _option(self, movement: int, name: str, found: dict[int, float], sense: bool = True) -> Option:
        name = self.dictionary.names.get(movement, name)
        features = [0.0] * len(FEATURES)
        for at, value in found.items():
            features[at] = value
        if sense:
            marks = _marks(name)
            features[6:9] = [max(a, b) for a, b in zip(features[6:9], marks[:3])]
        features[10] = _much(self.tables.uses[movement], 8)
        return Option(movement, name, tuple(features))

    def _of_word(self, word: str) -> tuple[Option, ...]:
        if word == NUMBER or not word.isalpha():
            return ()
        return self._signs_of(word) or next((signs for verb in infinitives(word) if (signs := self._signs_of(verb))), ())

    def _verb_of(self, word: str) -> str:
        """The verb of a word that only has the signs of a noun: "jogar" for "jogo", and nothing for "ajudo"."""
        verbs = [word[:-1] + ending for ending in ("ar", "er", "ir")]
        verbs = [verb for verb in verbs if verb in self.tables.form or verb.upper() in self.dictionary.by_word]
        if not verbs or lemma(word).endswith("r"):
            return ""
        return max(verbs, key=lambda verb: sum(seen for _, _, seen in self.tables.form.get(verb, [])))

    def _of_first_person(self, word: str) -> tuple[Option, ...]:
        """The signs of the verb: "eu acordo" has no ACORDO."""
        verb = self.verb_of(word)
        return tuple(option for option in self.of_word(verb) if not option.name.endswith("&" + word.upper())) if verb else ()

    def _signs_at(self, words: Sequence[str], at: int) -> list[Option]:
        """The signs of a word, without the ones that the sentence rules out: "me avise" has no 1S_AVISAR_2S, because it can
        be AVISAR or 2S_AVISAR_1S. `words` are in lower case."""
        word = normal(words[at])
        is_verb = is_first_person(words, at) and self.verb_of(word)
        signs = self.of_first_person(word) if is_verb else self.of_word(word)
        if not any(option.features[7] or option.name == NAME_SIGN for option in signs):
            return list(signs)
        doer, receiver = people(words, at)
        right = [option for option in signs if agrees(option.name, doer, receiver)]
        verbs = {option.verb for option in right}
        return [
            option
            for option in signs
            if option in right or (option.name != NAME_SIGN and option.verb not in verbs) or not right
        ]

    def _is_command(self, words: Sequence[str]) -> bool:
        """Whether the sentence starts with a verb that ends like a command: "respire fundo", "então coma"."""
        first = next((at for at, word in enumerate(words) if word not in BEFORE_A_COMMAND), None)
        if first is None:
            return False
        verbs = [words[first][:-1].upper() + ending for ending in COMMANDS.get(words[first][-1], ())]
        signs = {option.movement for option in self._signs_at(words, first)}
        names = [entry for verb in verbs for entry in self.dictionary.by_word.get(verb, ())]
        return any(movement in signs and name.split("&")[0] in verbs for movement, name in names)

    def _signs_of(self, word: str) -> tuple[Option, ...]:
        root = lemma(word)
        found: dict[int, dict[int, float]] = collections.defaultdict(dict)
        names: dict[int, str] = {}
        for table, key, at in ((self.tables.form, word, 0), (self.tables.lemma, root, 2)):
            for movement, chance, seen in table.get(key, [])[:10]:
                found[movement] |= {at: grade(chance), at + 1: _much(seen, 6)}
        for key, at in ((word.upper(), 4), (root.upper(), 5)):
            for movement, name in self.dictionary.entries(key):
                names.setdefault(movement, name)
                marks = _marks(name)
                found[movement] |= {at: 1.0} | {6 + i: mark for i, mark in enumerate(marks) if mark}
        options = [self._option(movement, names.get(movement, ""), values) for movement, values in found.items()]
        options = [option for option in options if not _is_accident(word, option)]
        known = self._with_verbs(sorted(options, key=_promise, reverse=True))
        return tuple(option for option in known if not _denies_another_verb(option, known))[: SLOTS - 1]

    def _with_verbs(self, options: list[Option]) -> tuple[Option, ...]:
        """INFORMAR shows the movement of AVISAR, so for "avise" it is the same verb as 2S_AVISAR_1S."""
        out: list[Option] = []
        for option in options:
            root, roots = root_of(option.name), self.dictionary.roots[option.movement]
            verb = next(
                (other.verb for other in out if root in self.dictionary.roots[other.movement] or root_of(other.name) in roots),
                len(out),
            )
            out.append(Option(option.movement, option.name, option.features, verb))
        return tuple(out)

    def of_sentence(self, tokens: Sequence[str]) -> list[list[Option]]:
        """The candidates of each word, after the ones of no word. People leave "eu" out, and the network puts EU back, from
        no word: "estou com fome" is EU FOME. But a command, "respire fundo", is not about who speaks."""
        words, plain = [normal(token) for token in tokens], [token.lower() for token in tokens]
        invented = {"EU"} if self._is_command(plain) else set()
        out = [[option for option in self.of_nothing if option.name not in invented]]
        out += [self._signs_at(plain, at) for at in range(len(plain))]
        for start in range(len(words)):
            for phrase in self._phrases_at(words, start):
                self._put_first(out[start + 1], *phrase)
            del out[start + 1][SLOTS - 1 :]
        for at, sense in senses_in(words, self.senses, LONGEST_PHRASE).items():
            out[at + 1] = [option for option in out[at + 1] if option.movement == sense.movement or _says_more(option, sense.size)]
            self._put_first(out[at + 1], sense.movement, "", 1.0, sense.size)
            for inside in range(at + 1, at + sense.size):
                out[inside + 1] = []
        return out

    def _put_first(self, options: list[Option], movement: int, name: str, chance: float, size: int, apart: int = 0) -> None:
        """Puts a sign of an expression first: together its words say more than each one alone."""
        old = next((option for option in options if option.movement == movement), None)
        features = list(old.features if old else self._option(movement, name, {}, sense=False).features)
        features[11], features[12] = max(features[11], chance), max(features[12], size / LONGEST_PHRASE)
        if old:
            options.remove(old)
            apart = old.apart & apart if words_of(old) == size else apart
        name, verb = (old.name, old.verb) if old else (self.dictionary.names[movement], -1)
        options.insert(0, Option(movement, name, tuple(features), verb, apart))

    def with_sense(self, tokens: Sequence[str]) -> set[int]:
        """The places of the words whose sign the words around choose, counted from 1. These cannot be spelled."""
        found = senses_in([normal(token) for token in tokens], self.senses, LONGEST_PHRASE)
        return {at + 1 + inside for at, sense in found.items() for inside in range(sense.size)}

    def _phrases_at(self, words: list[str], start: int) -> list[tuple[int, str, float, int, int]]:
        found = []
        for size in range(1, min(LONGEST_PHRASE, len(words) - start) + 1):
            run = tuple(words[start : start + size])
            apart = self.tables.apart
            found += [(movement, "", 1.0, size, 0) for movement in self.expressions.get(run, ())]
            found += [(m, "", grade(chance), size, apart.get((run, m), 0)) for m, chance, _ in self.tables.phrase.get(run, [])]
            entries = self.dictionary.by_phrase.get(tuple(map(fold, run)), [])
            found += [(movement, name, 1.0, size, 0) for movement, name in entries[:2]]
        return found


def _says_more(option: Option, size: int) -> bool:
    """Whether it is an expression of more words, and not one of the usual signs of the word itself."""
    return words_of(option) > size and not reaches(option, OF_WORD, CLEAR)


def _is_accident(word: str, option: Option) -> bool:
    """A sign seen for the word hardly once, whose name has nothing in common with it: "modéstia" is not CONVIVER. And the
    sign of a verb that often comes with a small word: "preciso de ajuda" is 1S_PEDIR_2S, and "de" is not."""
    f = option.features
    if f[4] or f[5]:
        return False
    if word in SMALL and (way_of(option.name) or option.name.startswith("NÃO_")):
        return (word, option.name) != ("não", LACKING)
    return max(f[1], f[3]) < _much(RARE, 6) and fold(root_of(option.name))[:5].lower() not in fold(word).lower()


def _denies_another_verb(option: Option, options: Sequence[Option]) -> bool:
    """Whether a sign such as NÃO_USAR is there only because the word was in a sentence with "não uso", as "facebook" was:
    people hardly ever sign it for the word, and the word has no USAR."""
    f = option.features
    if not option.name.startswith("NÃO_") or f[4] or f[5] or option.name == LACKING:
        return False
    if any(f[at] >= CLEAR and f[at + 1] >= TWICE for at in (0, 2)):
        return False
    return not any(other.verb == option.verb and not other.name.startswith("NÃO_") for other in options)


def root_of(name: str) -> str:
    """AJUDAR for AJUDAR, NÃO_AJUDAR, 1S_AJUDAR_2S and AJUDAR(+)."""
    word = re.sub(r"\([+-]\)", "", name.split("&")[0]).removeprefix("NÃO_")
    directed = DIRECTION.fullmatch(word)
    return directed[2] if directed else word


def _promise(option: Option) -> float:
    f = option.features
    return 3 * f[0] * (0.4 + 0.6 * f[1]) + 2 * f[2] * (0.4 + 0.6 * f[3]) + f[4] + f[5] - 0.5 * (f[6] + f[7] + f[8]) - 0.3 * f[9]
