"""Recordings of people spelling with one hand, and the single letters cut from them. spelled_samples.py uses both.

Words spelled in Spain (LSE-FS-UVigo) and in Belgium (LSFB), whose alphabets share most of their letters with Libras, and
the few ones found spelled in Libras (spelled_in_libras.tsv) inside collections made for something else.
"""

from __future__ import annotations

import json
import re
import unicodedata
from collections import defaultdict
from dataclasses import dataclass
from pathlib import Path
from typing import Collection, Iterable, NamedTuple, Sequence

import numpy as np

from letter_reader import ANSWERS, BONE_END, BONE_START, DIGITS, LEFT_HAND, LETTERS, RIGHT_HAND
from libras_sequence import FPS, mirror

SAME_IN_SPAIN = frozenset("ACDEFILMNORTUVWY")  # letters that look like those of Libras
SAME_IN_BELGIUM = frozenset("ABCDEFILMNOPRSUVWYZ")
SPANISH, BELGIAN = "BGHJKPQSXZÑ", "GHJKQTX"  # letters that these countries make in another way
TOKENS = ["", *ANSWERS, *("es" + letter for letter in SPANISH), *("fr" + letter for letter in BELGIAN)]
NUMBER_OF = {token: number for number, token in enumerate(TOKENS)}
MOVING = frozenset("HJKXZÇ")  # letters that are a movement
AVATAR, PICTURES = "AVATAR", "PICTURES"
SPELLED = Path(__file__).with_name("spelled_in_libras.tsv")
SPELLED_SENTENCE = "CPF ou número da conta"
CONVERSATION_FPS = 25  # of the Belgian recordings
FAR_BELOW = -3.0  # height that stands for a hand that is not seen
NOWHERE = -1.5  # the same for the network


class Sample(NamedTuple):
    hand: np.ndarray  # (T, 21, 3)
    other: np.ndarray  # (T, 3): see letter_reader.other_hand
    letters: list[int]


class Letter(NamedTuple):
    hand: np.ndarray  # (T, 21, 3): some frames in which it can be seen
    place: np.ndarray  # (3,): where that hand was on average, to know where it was for this letter
    moves: bool


Pool = dict[str, dict[str, list[Letter]]]  # letter or digit, then person


def letters_of(word: str) -> str:
    """The letters somebody makes to spell it. Only the cedilla has a letter of its own in Libras."""
    word = word.upper().replace("Ç", "\0")
    word = "".join(c for c in unicodedata.normalize("NFD", word) if not unicodedata.combining(c)).replace("\0", "Ç")
    return re.sub(f"[^{LETTERS}]", "", word)


# Shapes of the hand


def _unit(vectors: np.ndarray) -> np.ndarray:
    return vectors / np.maximum(np.linalg.norm(vectors, axis=-1, keepdims=True), 1e-6)


def bones(hands: np.ndarray) -> tuple[np.ndarray, np.ndarray]:
    """(T, 20, 3) directions and (T, 20) lengths."""
    steps = hands[:, BONE_END] - hands[:, BONE_START]
    lengths = np.linalg.norm(steps, axis=-1)
    return steps / np.maximum(lengths, 1e-6)[..., None], lengths


def hands_of(directions: np.ndarray, lengths: np.ndarray, wrists: np.ndarray) -> np.ndarray:
    fingers = (directions * lengths[..., None]).reshape(len(directions), 5, 4, 3).cumsum(2).reshape(len(directions), 20, 3)
    return np.concatenate([wrists[:, None], fingers + wrists[:, None]], 1).astype(np.float32)


def _palm(directions: np.ndarray) -> np.ndarray:
    """(T, 3, 3): the axes of the palm, in columns, from the bones between the wrist and the knuckles."""
    index, middle, little = (4 * finger for finger in (1, 2, 4))
    up = _unit(directions[:, middle])
    across = directions[:, index] - directions[:, little]
    across = _unit(across - (across * up).sum(-1, keepdims=True) * up)
    return np.stack([across, up, np.cross(across, up)], -1)


def _parts_of(rotation: np.ndarray, shares: np.ndarray) -> np.ndarray:
    """(N, 3, 3): these shares of one rotation."""
    angle = np.arccos(np.clip((np.trace(rotation) - 1) / 2, -1, 1))
    if angle < 1e-3:
        return np.repeat(np.eye(3)[None], len(shares), 0)
    if angle > np.pi - 1e-2:
        x, y, z = np.linalg.eigh((rotation + rotation.T) / 2)[1][:, -1]
    else:
        x, y, z = np.array([rotation[2, 1] - rotation[1, 2], rotation[0, 2] - rotation[2, 0],
                            rotation[1, 0] - rotation[0, 1]]) / (2 * np.sin(angle))
    cross = np.array([[0, -z, y], [z, 0, -x], [-y, x, 0]])
    turns = (angle * shares)[:, None, None]
    return np.eye(3) + np.sin(turns) * cross + (1 - np.cos(turns)) * (cross @ cross)


def between(before: np.ndarray, after: np.ndarray, count: int) -> np.ndarray:
    """``count`` hands on the way from one (21, 3) to another: the palm turns, the fingers move in it, the wrist travels."""
    shares = np.arange(1, count + 1) / (count + 1)
    shares = shares * shares * (3 - 2 * shares)
    (old, old_lengths), (new, new_lengths) = bones(before[None]), bones(after[None])
    old_palm, new_palm = _palm(old)[0], _palm(new)[0]
    turning = old_palm @ _parts_of(old_palm.T @ new_palm, shares)
    fingers = _unit((1 - shares)[:, None, None] * (old[0] @ old_palm) + shares[:, None, None] * (new[0] @ new_palm))
    shares = shares[:, None]
    return hands_of(fingers @ turning.transpose(0, 2, 1), (1 - shares) * old_lengths + shares * new_lengths,
                    (1 - shares) * before[0] + shares * after[0])


def other_hand(points: np.ndarray) -> np.ndarray:
    """Same as ``letter_reader.other_hand``, for one recording (T, 54, 3)."""
    hand = points[:, LEFT_HAND:RIGHT_HAND]
    seen = hand.any((1, 2)).astype(np.float32)
    height = np.where(seen > 0, hand[:, 0, 1], NOWHERE)
    step = np.r_[0, np.linalg.norm(np.diff(hand[:, 0, :2], axis=0), axis=1)] * seen * np.r_[0, seen[:-1]]
    return np.stack([seen, np.clip(height, NOWHERE, 1), np.clip(5 * step, 0, 2)], 1).astype(np.float32)


def heights(points: np.ndarray) -> tuple[float, float]:
    """How high the left and the right hand were on average."""
    left, right = (float(np.where(points[:, hand : hand + 21].any((1, 2)), points[:, hand, 1], FAR_BELOW).mean())
                   for hand in (LEFT_HAND, RIGHT_HAND))
    return left, right


def mirrored(points: np.ndarray) -> np.ndarray:
    return mirror(points.reshape(len(points), -1)).reshape(-1, 54, 3)


def spelling_hand_right(points: np.ndarray, margin: float = 0.05) -> np.ndarray:
    """The hand that spells is the highest one."""
    left, right = heights(points)
    return mirrored(points) if left > right + margin else points


# Recordings


class SpelledWord(NamedTuple):
    points: np.ndarray  # (T, 54, 3), 15 frames per second
    word: str
    person: str


@dataclass(frozen=True)
class SignFolder:
    """What ``sign_clips.py`` wrote."""

    folder: Path

    def clips(self, name: str) -> tuple[list[dict], np.ndarray]:
        notes = json.loads((self.folder / f"{name}.json").read_text(encoding="utf-8"))
        return notes["clips"], np.load(self.folder / f"{name}.npy", mmap_mode="r")


def person_of(signer: str) -> str:
    """The people of LIBRAS-EQT-UECE: "INFORMANTE 3" is "UECE 3"."""
    return "UECE " + signer[-1]


def raised(frames: np.ndarray, clip: dict) -> np.ndarray:
    first, last = map(int, clip["raised"])
    return np.asarray(frames[first : last + 1], np.float32).reshape(-1, 54, 3)


def spelled_table(path: Path = SPELLED) -> list[dict[str, str]]:
    lines = [line.split("\t") for line in path.read_text(encoding="utf-8").splitlines() if not line.startswith("#")]
    return [dict(zip(lines[0], line, strict=True)) for line in lines[1:]]


class SpelledInLibras:
    """Words and numbers that somebody really made with the hand, inside collections made for something else."""

    def __init__(self, signs: SignFolder, uece: Path, table: Path = SPELLED) -> None:
        self.words: list[SpelledWord] = []
        self.borrowed: list[SpelledWord] = []  # made as one quick sign, like PAI: these words are in the list of signs
        self.numbers: list[SpelledWord] = []
        self.taken: defaultdict[str, set[int]] = defaultdict(set)  # clips that are not signs without letters
        rows = spelled_table(table)
        for collection in dict.fromkeys(row["collection"] for row in rows if row["collection"] != "uece"):
            clips, frames = signs.clips(collection)
            for row in rows:
                if row["collection"] != collection:
                    continue
                numbers = [number for number, clip in enumerate(clips) if clip["sign"] == row["name"]]
                for number in numbers if row["take"] == "*" else numbers[int(row["take"]) - 1 :][:1]:
                    self.taken[collection].add(number)
                    self._add(raised(frames, clips[number]), row,
                              f"SIGNBANK {number}" if collection == "signbank" else clips[number]["person"])
        with np.load(uece, allow_pickle=False) as data:
            frames, ends = data["frames"], np.r_[0, data["ends"]]
            sentences, signers = data["sentences"].astype(str), data["signers"].astype(str)
        for row in rows:
            if row["collection"] == "uece":
                takes = np.flatnonzero((sentences == SPELLED_SENTENCE) & (signers == row["name"]))
                place = takes[int(row["take"]) - 1]
                self._add(frames[ends[place] : ends[place + 1]], row, person_of(row["name"]))

    def _add(self, frames: np.ndarray, row: dict[str, str], person: str) -> None:
        if row["letters"] == "?":
            return
        frames = frames[int(row["first"] or 0) : int(row["last"] or len(frames) - 1) + 1]
        points = np.asarray(frames, np.float32).reshape(-1, 54, 3)
        same_kind = self.numbers if row["letters"].isdigit() else self.borrowed if row["collection"] == "signbank" else self.words
        same_kind.append(SpelledWord(points, row["letters"], person))


class SpelledInSpain:
    """LSE-FS-UVigo, as ``extract_spelling.py`` stores it: each recording at its own speed, signing hand on the right."""

    def __init__(self, path: Path) -> None:
        with np.load(path, allow_pickle=False) as data:
            self.frames = data["frames"]
            self.ends = np.r_[0, data["ends"]]
            self.words, self.people, self.sets = (data[name].tolist() for name in ("words", "people", "sets"))
            self.speeds = data["speeds"].tolist()

    def tokens(self, number: int) -> list[int]:
        return [NUMBER_OF[letter if letter in SAME_IN_SPAIN else "es" + letter] for letter in self.words[number]]

    def length(self, number: int) -> float:
        """In frames of 1/15 second."""
        return float(self.ends[number + 1] - self.ends[number]) * FPS / self.speeds[number]

    def points(self, number: int, places: np.ndarray | None = None) -> np.ndarray:
        """At 15 frames per second, or these places of the recording."""
        first, last = self.ends[number], self.ends[number + 1]
        if places is None:
            count = max(int(self.length(number)), 2 * len(self.words[number]) + 2)
            places = np.linspace(0, last - first - 1, count).round().astype(int)
        return self.frames[first:last][places].reshape(-1, 54, 3)


class SpelledInBelgium:
    """Words spelled inside the conversations of LSFB, as ``extract_foreign_signs.py`` stores them."""

    def __init__(self, signs: SignFolder) -> None:
        self.recordings = json.loads((signs.folder / "lsfb.json").read_text(encoding="utf-8"))["recordings"]
        self.frames = np.load(signs.folder / "lsfb.npy", mmap_mode="r")
        self.spelled: list[list[tuple[float, float, str]]] = [
            sorted((recording["first"] + a, recording["first"] + b, letters_of(re.sub(r"\(.*", "", str(name)[3:])))
                   for a, b, name in recording["signs"] if str(name).lower().startswith("fs:"))
            for recording in self.recordings]
        self.words = [(number, place) for number, words in enumerate(self.spelled)
                      for place, (first, last, word) in enumerate(words) if word and last - first >= 2]
        people = sorted({recording["person"] for recording, words in zip(self.recordings, self.spelled) if words})
        self.tested = frozenset(people[2::5])

    def person(self, word: tuple[int, int]) -> str:
        return self.recordings[word[0]]["person"]

    def sample(self, word: tuple[int, int], before: float = 5, after: float = 5, faster: float = 1.0) -> Sample:
        """The word and these frames around it. Another word that would be cut stays out, one that fits counts too."""
        recording, words = self.recordings[word[0]], self.spelled[word[0]]
        first = max(words[word[1]][0] - before, recording["first"])
        last = min(words[word[1]][1] + after, recording["last"])
        for place, (a, b, text) in enumerate(words):
            if b < first or a > last or place == word[1] or (a >= first and b <= last and text):
                continue
            if place < word[1]:
                first = max(first, b + 1)
            else:
                last = min(last, a - 1)
        letters = [NUMBER_OF["fr" + letter if letter in BELGIAN else letter]
                   for a, b, text in words if text and a >= first - 0.5 and b <= last + 0.5 for letter in text]
        places = np.arange(first, last + 0.01, CONVERSATION_FPS / FPS * faster).round().astype(int)
        places = places[places < len(self.frames)]
        points = np.asarray(self.frames[places], np.float32).reshape(-1, 54, 3)
        inside = (places >= words[word[1]][0]) & (places <= words[word[1]][1])
        left, right = heights(points[inside] if inside.any() else points)
        points = mirrored(points) if left > right else points
        return Sample(points[:, RIGHT_HAND:], other_hand(points), letters)


# Single letters


def save_letters(path: Path, pool: Pool) -> None:
    rows = [(letter, person, one) for letter, people in pool.items() for person, letters in people.items() for one in letters]
    np.savez_compressed(
        path, hands=np.concatenate([one.hand for *_, one in rows]), ends=np.cumsum([len(one.hand) for *_, one in rows]),
        letters=np.array([letter for letter, *_ in rows]), people=np.array([person for _, person, _ in rows]),
        places=np.array([one.place for *_, one in rows], np.float32), moves=np.array([one.moves for *_, one in rows]))


def load_letters(path: Path) -> Pool:
    with np.load(path, allow_pickle=False) as data:
        hands = np.split(data["hands"], data["ends"][:-1])
        rows = zip(data["letters"].tolist(), data["people"].tolist(), hands, data["places"], data["moves"].tolist())
    pool: Pool = {}
    for letter, person, *one in rows:
        pool.setdefault(letter, {}).setdefault(person, []).append(Letter(*one))
    return pool


def merge(pools: Iterable[Pool]) -> Pool:
    everything: defaultdict[str, dict[str, list[Letter]]] = defaultdict(dict)
    for pool in pools:
        for letter, people in pool.items():
            for person, letters in people.items():
                everything[letter].setdefault(person, []).extend(letters)
    return dict(everything)


def _made(hand: np.ndarray, lower: float = 0.3) -> np.ndarray:
    """The frames in which the hand is up, or this much lower."""
    height = np.where(hand.any((1, 2)), hand[:, 0, 1], -9)
    up = np.flatnonzero(height >= height.max() - lower)
    hand = hand[up[0] : up[-1] + 1]
    return hand[hand.any((1, 2))]


def _still(hand: np.ndarray) -> np.ndarray:
    """The frames in which it moves least, not counting how it got there."""
    speed = np.r_[9, np.linalg.norm(np.diff(hand, axis=0), axis=2).mean(1)]
    frames = np.flatnonzero(speed <= max(np.quantile(speed, 0.5), 0.01))
    late = frames[frames >= 0.3 * len(hand)]
    return hand[late if len(late) else frames]


def alphabet_of(clips: dict[str, np.ndarray]) -> dict[str, list[Letter]]:
    """The letters of one person who made each of them alone: (T, 21, 3) from raising to lowering the hand."""
    made = {letter: _made(hand, 0.75 if letter in "KXZPJ" else 0.3) for letter, hand in clips.items()}
    place = np.mean([hand[:, 0].mean(0) for letter, hand in made.items() if letter in "ACDEILORSUVW"], 0)
    found: dict[str, list[Letter]] = {}
    for letter, hand in made.items():
        found[letter] = [Letter(hand, place, True)] if letter in MOVING or letter == "Y" else []
        if letter not in MOVING:
            found[letter].append(Letter(_still(hand), place, False))
    return found


def digit_of(hand: np.ndarray) -> Letter:
    hand = _made(hand)
    return Letter(_still(hand), hand[:, 0].mean(0), False)


def cut_letters(hand: np.ndarray, word: str, centres: Sequence[float], moving: Collection[str] = (), share: float = 0.3,
                most: float = 3, edge: float = 1) -> list[Letter | None]:
    """The frames of each letter of a word (T, 21, 3): not halfway to the next one, and at most ``most`` on each side."""
    seen = hand.any((1, 2))
    place = hand[seen][:, 0].mean(0)
    found: list[Letter | None] = []
    for j, letter in enumerate(word):
        moves = letter in moving
        before = centres[j] - centres[j - 1] if j else None
        after = centres[j + 1] - centres[j] if j < len(word) - 1 else None
        if moves:
            first = centres[j] - (3 if before is None else 0.45 * before)
            last = centres[j] + (4 if after is None else 0.45 * after)
        else:
            first = centres[j] - (edge if before is None else min(share * before, most))
            last = centres[j] + (edge if after is None else min(share * after, most))
        frames = np.arange(max(int(np.ceil(first)), 0), min(int(last), len(hand) - 1) + 1)
        frames = frames[seen[frames]] if len(frames) else frames
        enough = len(frames) >= (3 if moves else 1)
        found.append(Letter(hand[frames].astype(np.float32), place.astype(np.float32), moves) if enough else None)
    return found
