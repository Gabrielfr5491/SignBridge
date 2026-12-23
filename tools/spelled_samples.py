"""What the network of letter_reader.py learns from: words put together letter by letter, real spelling and signing.

Few open recordings show somebody spelling in Libras. So most examples are made here: the letters of a word, each one cut
from a recording of some person, follow one another in the hand of a single person, as fast and as loosely as people
spell. The others are real: words spelled in Spain and in Belgium, words and numbers found in Libras, and signing without
letters.

Whoever is in the examples only signing, or only spelling, teaches the network to tell people apart instead of letters.
So a person who is left out of the training is left out of every kind of example.
"""

from __future__ import annotations

import re
from collections import Counter, defaultdict
from dataclasses import dataclass, field
from pathlib import Path
from typing import Collection, Iterator, NamedTuple, Sequence

import numpy as np

from letter_reader import DIGITS, LETTERS, RIGHT_HAND
from libras_sequence import FPS
from sign_clips import AVATAR_SIZE
from spelled_clips import (
    AVATAR, CONVERSATION_FPS, NOWHERE, NUMBER_OF, PICTURES, SAME_IN_SPAIN, Letter, Pool, Sample, SignFolder,
    SpelledInBelgium, SpelledInLibras, SpelledInSpain, SpelledWord, alphabet_of, between, bones, digit_of, hands_of,
    letters_of, load_letters, merge, mirrored, other_hand, person_of, spelling_hand_right)

HARD = "KPZ"  # letters that few recordings show
LOOKS_LIKE = {"0": "O", "2": "V", "3": "W", "8": "S"}  # digits made as a letter
ENOUGH_LETTERS = 11  # of one person, to spell whole words with that hand
COLLECTIONS = ("avatar", "signbank", "minds", "signedu", "synae", "swl", "bim", "usl")  # signs without letters
SHORT_NAMES = ("avatar", "signbank", "synae")  # here a short name can be a word that is spelled
DATES = {"dia 10": "10", "dia 15": "15", "dia 30": "30", "dia 01": "1"}  # how sentences of LIBRAS-EQT-UECE end
OTHER_NUMBERS = re.compile("cpf|pix|2ª|sete", re.IGNORECASE)  # sentences with letters, or with digits not in DATES


@dataclass(frozen=True)
class Texts:
    """What the words put together here say."""

    first_names: Sequence[str]
    surnames: Sequence[str]
    others: Sequence[str]
    signs: Sequence[str]  # names of signs, only because they are common words

    @classmethod
    def of(cls, words: Path, signs: Collection[str]) -> Texts:
        """The list of the site, whose first two parts are first names and surnames, and names of signs."""
        parts: list[list[str]] = []
        for line in words.read_text(encoding="utf-8").splitlines():
            if line.startswith("#"):
                parts.append([])
            elif parts:
                parts[-1] += [letters_of(word) for word in line.split()]
        first_names, surnames, *others = [part for part in parts if part]
        common = [letters_of(sign) for sign in signs if "_" not in sign]
        return cls(first_names, surnames, [word for part in others for word in part],
                   [word for word in common if 3 <= len(word) <= 10])

    def next_letters(self) -> dict[str, tuple[list[str], np.ndarray]]:
        """Which letters follow each one in Portuguese, and how often. "^" is before the first letter."""
        pairs = Counter(pair for word in (*self.first_names, *self.surnames, *self.signs) for pair in zip("^" + word, word + "$"))
        after = {letter: [b for a, b in pairs if a == letter and b != "$"] for letter in "^" + LETTERS}
        return {letter: (others, np.array([pairs[letter, other] ** 0.5 for other in others]))
                for letter, others in after.items() if others}


class Sign(NamedTuple):
    frames: np.ndarray  # (T, 162)
    person: str


def size_of(hand: np.ndarray) -> np.ndarray:
    """(20,): the usual length of each bone of (T, 21, 3)."""
    return np.median(bones(hand[hand.any((1, 2))])[1], 0)


def resized(hand: np.ndarray, size: np.ndarray) -> np.ndarray:
    """The same movement by a hand with these bones."""
    seen = hand.any((1, 2))
    directions, lengths = bones(hand[seen])
    out = np.zeros_like(hand)
    longer = np.clip(size / np.maximum(np.median(lengths, 0), 1e-3), 0.6, 1.7)
    out[seen] = hands_of(directions, lengths * longer, hand[seen][:, 0])
    return out


@dataclass
class Samples:
    """An endless supply of examples."""

    rng: np.random.Generator
    texts: Texts
    pool: Pool
    in_libras: Collection[str]  # people of the pool who know Libras
    sizes: dict[str, np.ndarray]  # lengths of the bones of each person
    people: Sequence[str]  # whose hands spell the words put together
    spain: SpelledInSpain
    spanish_words: Sequence[int]
    belgium: SpelledInBelgium
    belgian_words: Sequence[tuple[int, int]]
    words: Sequence[SpelledWord]  # really spelled in Libras
    signs: Sequence[Sequence[Sign]]  # of each collection, without letters
    sentences: Sequence[np.ndarray] = ()  # (T, 162) in Libras, without letters
    dates: Sequence[tuple[np.ndarray, str]] = ()  # (T, 162) with one number
    numbers: Sequence[SpelledWord] = ()  # only a number
    signers_spell: float = 0.5  # share of the words put together that are spelled by the hand of somebody who signs
    speeds: tuple[float, float] = (1.7, 6.2)  # letters per second
    following: dict[str, tuple[list[str], np.ndarray]] = field(init=False)
    signs_of: dict[str, list[Sign]] = field(init=False)

    def __post_init__(self) -> None:
        self.following = self.texts.next_letters()
        self.signs_of = defaultdict(list)
        for sign in (sign for signs in self.signs for sign in signs):
            self.signs_of[sign.person].append(sign)

    def _one_of(self, choices: Sequence):
        return choices[self.rng.integers(len(choices))]

    def _between(self, low: float, high: float) -> float:
        """As often from 1 to 2 as from 2 to 4."""
        return float(np.exp(self.rng.uniform(np.log(low), np.log(high))))

    def text(self) -> str:
        """A name, a common word, letters that sound like Portuguese or, for the rare ones, any letters."""
        kind = self.rng.random()
        for share, words in ((0.42, self.texts.first_names), (0.55, self.texts.surnames), (0.62, self.texts.others),
                             (0.72, self.texts.signs)):
            if kind < share:
                return self._one_of(words)
        count, text = int(self.rng.integers(2, 9)), "^"
        if kind < 0.86:
            while len(text) <= count and text[-1] in self.following:
                letters, weights = self.following[text[-1]]
                text += letters[self.rng.choice(len(letters), p=weights / weights.sum())]
            return text[1:]
        return "".join(self.rng.choice(list(LETTERS + "BGHJKPQSXZÇ"), count))

    def _who_made(self, letter: str, person: str | None, own: bool, libras_first: bool) -> str:
        """Whose recording of a letter to use in a word that ``person`` spells."""
        makers = self.pool[letter]
        libras = [maker for maker in makers if maker in self.in_libras]
        if person in makers and own and not (libras_first and self.rng.random() < 0.5):
            return person
        if libras and (self.rng.random() < (0.6 if letter in HARD else 0.35) or len(makers) <= len(libras)):
            return self._one_of(libras)
        if PICTURES in makers and self.rng.random() < 0.3:
            return PICTURES
        return self._one_of([maker for maker in makers if maker not in self.in_libras and maker != PICTURES] or libras)

    def _frames_of(self, one: Letter, lasts: float) -> np.ndarray:
        rng, count = self.rng, len(one.hand)
        if one.moves:
            frames = max(int(lasts * rng.uniform(1.0, 1.9)), 3)
            first, last = rng.uniform(0, 0.25), rng.uniform(0.75, 1)
            return np.linspace(first * (count - 1), last * (count - 1), frames).round().astype(int)
        frames, first = max(int(round(lasts * rng.uniform(0.3, 0.62))), 1), rng.integers(count)
        if count == 1:
            return np.zeros(frames, int)
        return np.clip(first + np.arange(frames) * (1 if rng.random() < 0.5 else -1), 0, count - 1)

    def composed(self, text: str | None = None, person: str | None = None, alone: bool = False) -> Sample:
        """A word put together from single letters, in the hand of one person: somebody who spelled or somebody who only
        signed. Without the second kind, the network learns who never spells and is blind to letters in those hands."""
        rng = self.rng
        text = text or self.text()
        own = rng.random() < 0.85 or person is not None  # use the letters this person made
        signer = self._somebody_who_signs() if person is None and rng.random() < self.signers_spell else None
        if signer is None:
            person = person or self._one_of(self.people)
            size = self.sizes[person]
        else:
            size = size_of(self._hand_of(signer))
        rate = self._between(*self.speeds)
        base = np.array([rng.uniform(-0.85, -0.1), rng.uniform(-0.55, 0.35), rng.uniform(-0.6, 0)])
        slide = rng.uniform(-0.02, 0.07) if rng.random() < 0.5 else 0.0  # some people move sideways as they spell
        libras_first = rng.random() < 0.3
        hands: list[np.ndarray] = []
        for j, letter in enumerate(text):
            maker = self._who_made(letter, person, own, libras_first)
            one = self._one_of(self.pool[letter][maker])
            lasts = FPS / rate * float(np.exp(rng.normal(0, 0.22)))
            hand = one.hand[self._frames_of(one, lasts)]
            directions, lengths = bones(hand)
            turn = rng.normal(0, 0.3)
            directions = directions @ np.array(
                [[np.cos(turn), 0, -np.sin(turn)], [0, 1, 0], [np.sin(turn), 0, np.cos(turn)]], np.float32)
            if maker != person or person is None:
                lengths = lengths * np.clip(size / np.maximum(self.sizes[maker], 1e-3), 0.6, 1.7)
            wrists = (base + (hand[:, 0] - one.place) * rng.uniform(0.5, 1.1) + np.array([slide * j, 0, 0])
                      + rng.normal(0, 0.012, 3))
            if j and text[j - 1] == letter:  # a letter made twice moves aside
                wrists = wrists + np.array([rng.uniform(0.04, 0.2) * (1 if slide >= 0 else -1), 0, 0])
                base = base + np.array([0.06, 0, 0])
            hand = hands_of(directions, lengths, wrists)
            pause = max(int(round(lasts * rng.uniform(0.38, 0.7))), 1)
            if hands:
                hands.append(between(hands[-1][-1], hand[0], pause))
            hands.append(hand)
        hand = np.concatenate(hands)
        other = np.zeros((len(hand), 3), np.float32)
        other[:, 1] = NOWHERE
        if rng.random() < 0.35:
            other[:, 0], other[:, 1] = 1, rng.uniform(-1.4, -0.5)
        if not alone:
            hand, other = self._among_signs(hand, other, size, signer and signer.person)
        return Sample(hand, other, [NUMBER_OF[letter] for letter in text])

    def number(self) -> Sample:
        """Digits one after the other, as in a phone number."""
        count = int(self.rng.choice([1, 2, 3, 4, 5, 8, 9, 11], p=[0.05, 0.15, 0.2, 0.15, 0.1, 0.1, 0.1, 0.15]))
        return self.composed("".join(self.rng.choice(list(DIGITS), count)))

    @staticmethod
    def _hand_of(sign: Sign) -> np.ndarray:
        return np.asarray(sign.frames, np.float32).reshape(-1, 54, 3)[:, RIGHT_HAND:]

    def _somebody_who_signs(self) -> Sign | None:
        sign = self._one_of(self._one_of(self.signs))
        return sign if self._hand_of(sign).any() else None

    def sign(self, most: int | None = None, person: str | None = None) -> tuple[np.ndarray, np.ndarray]:
        """A sign without letters, or ``most`` frames of it."""
        sign = self._one_of(self.signs_of[person] if person else self._one_of(self.signs))
        points = np.asarray(sign.frames, np.float32).reshape(-1, 54, 3)
        if most is not None and len(points) > most:
            start = self.rng.integers(len(points) - most + 1)
            points = points[start : start + most]
        return points[:, RIGHT_HAND:], other_hand(points)

    def _among_signs(self, hand: np.ndarray, other: np.ndarray, size: np.ndarray, person: str | None = None
                     ) -> tuple[np.ndarray, np.ndarray]:
        """A bit of some sign before and after, by the same hand, with the way from one to the other."""
        rng, hands, others = self.rng, [hand], [other]
        for after in (False, True):
            if rng.random() < 0.3:
                continue
            sign, resting = self.sign(int(rng.integers(4, 26)), person)
            seen = np.flatnonzero(sign.any((1, 2)))
            if not len(seen):
                continue
            sign, resting = sign[seen[0] : seen[-1] + 1], resting[seen[0] : seen[-1] + 1]
            sign = sign if person else resized(sign, size)
            here, there = (hands[-1][-1], sign[0]) if after else (hands[0][0], sign[-1])
            if not (here.any() and there.any()):
                continue
            count = int(rng.integers(2, 7))
            if after:
                hands += [between(here, there, count), sign]
                others += [np.repeat(resting[:1], count, 0), resting]
            else:
                hands[:0] = [sign, between(there, here, count)]
                others[:0] = [resting, np.repeat(resting[-1:], count, 0)]
        return np.concatenate(hands), np.concatenate(others)

    def _places(self, count: int, frames: int) -> np.ndarray:
        """``frames`` places of a recording that has ``count``, not quite evenly spaced."""
        places = np.linspace(0, count - 1, frames) + self.rng.normal(0, 0.3, frames)
        return np.clip(places.round().astype(int), 0, count - 1)

    def in_brazil(self) -> Sample:
        """A word really spelled in Libras, faster or slower."""
        points, word = self._one_of(self.words)[:2]
        faster = self._between(0.85, max(1.1, min(3.2, len(points) / len(word) / 3)))
        places = self._places(len(points), max(int(len(points) / faster), 2 * len(word) + 2))
        hand, other = points[places, RIGHT_HAND:], other_hand(points)[places]
        if self.rng.random() < 0.4 and hand[0].any() and hand[-1].any():
            hand, other = self._among_signs(hand, other, size_of(hand))
        return Sample(hand, other, [NUMBER_OF[letter] for letter in word])

    def in_spain(self) -> Sample:
        word = self._one_of(self.spanish_words)
        letters, frames = self.spain.tokens(word), self.spain.length(word)
        faster = self._between(0.75, max(1.05, min(3.0, frames / len(letters) / 3)))
        count = int(self.spain.ends[word + 1] - self.spain.ends[word])
        points = self.spain.points(word, self._places(count, max(int(frames / faster), 2 * len(letters) + 2)))
        hand, other = points[:, RIGHT_HAND:], other_hand(points)
        if self.rng.random() < 0.3:
            hand, other = self._among_signs(hand, other, size_of(hand))
        return Sample(hand, other, letters)

    def in_belgium(self) -> Sample:
        word = self._one_of(self.belgian_words)
        before, after = self.rng.integers(3, 70, 2)
        return self.belgium.sample(word, before, after, self._between(0.75, 1.15))

    def sentence(self) -> Sample:
        """A whole sentence in Libras: with the day of a month, or with neither letters nor digits. Sometimes only a number."""
        kind = self.rng.random()
        if self.dates and kind < 0.35:
            frames, number = self._one_of(self.dates)
        elif self.sentences and kind < 0.85:
            frames, number = self._one_of(self.sentences), ""
        else:
            frames, number, _ = self._one_of(self.numbers)
        points = spelling_hand_right(np.asarray(frames, np.float32).reshape(-1, 54, 3))
        faster = self._between(0.8, 1.3)
        points = points[self._places(len(points), max(int(len(points) / faster), 2 * len(number) + 2))]
        return Sample(points[:, RIGHT_HAND:], other_hand(points), [NUMBER_OF[digit] for digit in number])

    def nothing(self) -> Sample:
        """Some seconds of a conversation in which nobody spells, or a few signs in a row."""
        rng = self.rng
        if rng.random() < 0.6:
            for _ in range(50):
                place = rng.integers(len(self.belgium.recordings))
                recording, count = self.belgium.recordings[place], int(rng.integers(45, 130))
                if recording["person"] in self.belgium.tested or recording["last"] - recording["first"] < count + 10:
                    continue
                first = rng.integers(recording["first"], recording["last"] - count)
                if any(b >= first and a <= first + count for a, b, _ in self.belgium.spelled[place]):
                    continue
                frames = np.arange(first, first + count, CONVERSATION_FPS / FPS).round().astype(int)
                points = np.asarray(self.belgium.frames[frames], np.float32).reshape(-1, 54, 3)
                if points[:, RIGHT_HAND:].any((1, 2)).mean() < 0.5:
                    continue
                points = mirrored(points) if rng.random() < 0.3 else points
                return Sample(points[:, RIGHT_HAND:], other_hand(points), [])
        hands: list[np.ndarray] = []
        others: list[np.ndarray] = []
        for _ in range(int(rng.integers(1, 5))):
            hand, other = self.sign()
            if hands and hands[-1][-1].any() and hand[0].any():
                count = int(rng.integers(2, 6))
                hands.append(between(hands[-1][-1], hand[0], count))
                others.append(np.repeat(other[:1], count, 0))
            hands.append(hand)
            others.append(other)
        return Sample(np.concatenate(hands)[:110], np.concatenate(others)[:110], [])

    def slower_camera(self, sample: Sample) -> Sample:
        """Fewer frames per second, or a tracker that smooths: no kind of example may be told by how clean it is."""
        rng = self.rng
        hand, other, letters = sample
        if rng.random() < 0.6 and len(hand) > 6:
            step = rng.uniform(1.0, 2.1)
            times = np.arange(len(hand), dtype=np.float32)
            taken = np.clip(np.round(np.arange(rng.uniform(0, step), len(hand) + step, step)), 0, len(hand) - 1)
            taken = np.unique(taken).astype(int)
            place = np.clip(np.searchsorted(taken, times, side="right") - 1, 0, len(taken) - 1)
            before, after = taken[place], taken[np.minimum(place + 1, len(taken) - 1)]
            share = np.where(after > before, np.clip((times - before) / np.maximum(after - before, 1), 0, 1), 0)[:, None, None]
            both = (hand[before].any((1, 2)) & hand[after].any((1, 2)))[:, None, None]
            nearest = np.where(share < 0.5, hand[before], hand[after])
            other = np.where(share[:, :, 0] < 0.5, other[before], other[after])
            hand = np.where(both, (1 - share) * hand[before] + share * hand[after], nearest).astype(np.float32)
        if rng.random() < 0.3 and len(hand) > 4:
            last = len(hand) - 1
            around = np.stack([hand[np.r_[0, np.arange(last)]], hand, hand[np.r_[np.arange(1, last + 1), last]]])
            seen = around.any((2, 3)).all(0)[:, None, None]
            hand = np.where(seen, 0.25 * around[0] + 0.5 * around[1] + 0.25 * around[2], hand).astype(np.float32)
        return Sample(hand, other, letters)


def readable(sample: Sample) -> bool:
    """CTC needs a frame for each letter and one more between two equal letters."""
    twice = sum(a == b for a, b in zip(sample.letters, sample.letters[1:]))
    return len(sample.hand) >= len(sample.letters) + twice


def batches(samples: Samples, size: int, mix: dict[str, int], longest: int = 170) -> Iterator[list[Sample]]:
    """Examples of about the same length together. ``mix``: how many of each kind are drawn before they are put in order."""
    while True:
        drawn = [getattr(samples, kind)() for kind, count in mix.items() for _ in range(count)]
        drawn = [one if one.letters else Sample(one.hand[:longest], one.other[:longest], []) for one in drawn]
        drawn = [samples.slower_camera(one) for one in drawn if len(one.hand) <= longest]
        drawn = sorted(filter(readable, drawn), key=lambda one: len(one.hand) + samples.rng.uniform(0, 6))
        groups = [drawn[first : first + size] for first in range(0, len(drawn) - size // 2, size)]
        samples.rng.shuffle(groups)
        yield from groups


# Where everything comes from


def signs_without_letters(folder: SignFolder, spelled: dict[str, set[int]], left_out: Collection[str]) -> list[list[Sign]]:
    collections = []
    for name in COLLECTIONS:
        clips, frames = folder.clips(name)
        signs = []
        for number, clip in enumerate(clips):
            letters = re.sub(r"[\W\d]", "", clip["sign"])
            unclear = name in SHORT_NAMES and len(letters) <= 4 or name == "avatar" and not re.search("[AEIOU]", letters_of(letters))
            stays = not {name.upper(), clip["person"]} & set(left_out)
            if stays and not unclear and number not in spelled.get(name, ()):
                first, last = map(int, clip["raised"])
                signs.append(Sign(frames[first : last + 1], clip["person"]))
        if signs:
            collections.append(signs)
    return collections


def sentences_in_libras(path: Path, left_out: Collection[str]) -> tuple[list[np.ndarray], list[tuple[np.ndarray, str]]]:
    """Of LIBRAS-EQT-UECE: the ones without letters or digits, and the ones that end with the day of a month."""
    with np.load(path, allow_pickle=False) as data:
        frames, ends = data["frames"], np.r_[0, data["ends"]]
        said, signers = data["sentences"].tolist(), data["signers"].tolist()
    plain, dates = [], []
    for place, (sentence, signer) in enumerate(zip(said, signers, strict=True)):
        if person_of(signer) in left_out or OTHER_NUMBERS.search(sentence):
            continue
        recording = frames[ends[place] : ends[place + 1]]
        number = next((digits for day, digits in DATES.items() if sentence.lower().endswith(day)), None)
        if number:
            dates.append((recording, number))
        else:
            plain.append(recording)
    return plain, dates


def letters_of_avatar(path: Path) -> Pool:
    """The avatar makes every letter and every digit as a sign."""
    with np.load(path, allow_pickle=False) as data:
        frames, ends, names = data["frames"], np.r_[0, data["ends"]], data["names"].tolist()
    alone = {}
    for name in LETTERS + DIGITS:
        place = names.index(name)
        points = np.asarray(frames[ends[place] : ends[place + 1]], np.float32).reshape(-1, 54, 3) * np.float32(AVATAR_SIZE)
        alone[name] = spelling_hand_right(points)[:, RIGHT_HAND:]
    made = alphabet_of({letter: alone[letter] for letter in LETTERS})
    return {**{letter: {AVATAR: letters} for letter, letters in made.items()},
            **{digit: {AVATAR: [digit_of(alone[digit])]} for digit in DIGITS}}


def gather(spelling: Path, signs: SignFolder, avatar: Path, uece: Path, words: Path, rng: np.random.Generator,
           left_out: Collection[str] = (), everything: bool = False) -> Samples:
    """``spelling`` is the folder of ``extract_spelling.py``, with the letters that ``train_letter_reader.py cut`` finds.

    ``left_out``: people ("UECE 4") or whole collections ("SYNAE", "SIGNBANK"). ``everything`` learns also from the
    people of Spain and Belgium who are kept for tests.
    """
    left_out = frozenset(left_out)
    libras, spain, belgium = SpelledInLibras(signs, uece), SpelledInSpain(spelling / "spanish.npz"), SpelledInBelgium(signs)
    tested = frozenset() if everything else belgium.tested | {
        person for person, part in zip(spain.people, spain.sets, strict=True) if part != "train"}

    def stays(person: str) -> bool:
        return not {person, person.split()[0]} & (left_out | tested)

    def known(*names: str) -> list[Pool]:
        return [load_letters(spelling / f"{name}.npz") for name in names if (spelling / f"{name}.npz").exists()]

    def only_known(pools: Sequence[Pool]) -> Pool:
        found = {letter: {person: letters for person, letters in people.items() if stays(person)}
                 for letter, people in merge(pools).items()}
        return {letter: people for letter, people in found.items() if people}

    digits: Pool = defaultdict(dict)
    for one in libras.numbers:
        hand = one.points[:, RIGHT_HAND:]
        if len(one.word) == 1 and hand.any((1, 2)).mean() > 0.5:
            digits[one.word].setdefault(one.person, []).append(digit_of(hand))
    brazil = only_known([letters_of_avatar(avatar), digits, *known("alphabet", "cut-libras")])
    pool = merge([only_known(known("pictures", "cut-abroad")), brazil])
    for digit, letter in LOOKS_LIKE.items():
        for person, letters in pool[letter].items():
            if person not in (AVATAR, PICTURES):
                pool[digit].setdefault(person, []).extend(letters)
    hands = defaultdict(list)
    for people in pool.values():
        for person, letters in people.items():
            hands[person] += [one.hand for one in letters]
    many = [person for person in hands if sum(person in pool.get(letter, ()) for letter in SAME_IN_SPAIN) >= ENOUGH_LETTERS]
    sentences, dates = sentences_in_libras(uece, left_out)
    without_letters = signs_without_letters(signs, libras.taken, left_out)
    names = {clip["sign"] for clip in signs.clips("avatar")[0]}
    return Samples(
        rng=rng, texts=Texts.of(words, sorted(names)), pool=pool,
        in_libras={person for people in brazil.values() for person in people},
        sizes={person: size_of(np.concatenate(frames)) for person, frames in hands.items()},
        people=[person for person in many if person in spain.people] or many,
        spain=spain, spanish_words=[number for number, person in enumerate(spain.people) if person not in tested],
        belgium=belgium, belgian_words=[word for word in belgium.words if belgium.person(word) not in tested],
        words=[word for word in libras.words if stays(word.person)], signs=without_letters, sentences=sentences, dates=dates,
        numbers=[one for one in libras.numbers if len(one.word) > 1 and stays(one.person)])
