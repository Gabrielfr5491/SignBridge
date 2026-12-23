"""How well networks of letter_reader.py read people they never saw, with the rules of the site.

    python evaluate_letter_reader.py run/test.pt spelling_folder signs_folder avatar.npz uece.npz

Everybody tested has to be somebody the network was trained without (--leave-out SYNAE SIGNBANK "UECE 4" "UECE 5").
"""

from __future__ import annotations

import argparse
from pathlib import Path
from typing import Collection, Iterable, Sequence

import numpy as np
import torch

from letter_reader import (
    DIGITS, LEFT_HAND, MARGIN, OPTIONS, QUIET, RIGHT_HAND, LetterReader, Spelling, likelihoods, log_probabilities, spellings)
from spelled_clips import (
    SPELLED_SENTENCE, Sample, SignFolder, SpelledInBelgium, SpelledInLibras, SpelledInSpain, letters_of, other_hand, person_of,
    spelling_hand_right)
from spelled_samples import Samples, gather, sentences_in_libras, signs_without_letters
from train_letter_reader import BELGIUM, SPAIN, WORDS, answers_among, read, restore, spelled_words

SPEEDS = ((2.0, 4.0), (4.0, 6.0))  # letters per second
ALPHABET = "SYNAE"  # the person who made each letter alone


def closest(answers: np.ndarray, word: Spelling, words: Sequence[str], quiet: float = QUIET) -> list[str]:
    """The words of a list that the site offers for one that was found."""
    likely = likelihoods(answers[max(word.first - MARGIN, 0) : word.last + MARGIN + 1], words, quiet)
    return [words[place] for place in np.argsort(-likely, kind="stable")[:OPTIONS] if likely[place] > 0]


def mistakes(seen: Sequence, made: Sequence) -> int:
    """How many letters are wrong, missing or too many."""
    row = list(range(len(made) + 1))
    for i, letter in enumerate(seen, 1):
        before, row[0] = row[0], i
        for j, other in enumerate(made, 1):
            before, row[j] = row[j], min(row[j] + 1, row[j - 1] + 1, before + (letter != other))
    return row[-1]


def names_spelled(samples: Samples, words: Sequence[str], count: int, speeds: tuple[float, float]
                  ) -> list[tuple[np.ndarray, str]]:
    """Words of the list put together from the letters of one person, with bits of signs before and after."""
    samples.pool = {letter: {ALPHABET: people[ALPHABET]} for letter, people in samples.pool.items() if ALPHABET in people}
    samples.speeds = speeds
    possible = [word for word in words if len(word) <= 10 and set(word) <= samples.pool.keys()]
    chosen = [possible[place] for place in samples.rng.permutation(len(possible))[:count]]
    return [(_points(samples.composed(word, ALPHABET)), word) for word in chosen]


def numbers_made(samples: Samples, left_out: Collection[str], count: int) -> list[np.ndarray]:
    """The same with 3 to 11 digits, those that people of these collections made."""
    makers = {digit: {person: made for person, made in samples.pool[digit].items() if person.split()[0] in left_out}
              for digit in DIGITS}
    samples.pool = {digit: people for digit, people in makers.items() if people}
    samples.speeds = SPEEDS[0]
    texts = ["".join(samples.rng.choice(sorted(samples.pool), samples.rng.integers(3, 12))) for _ in range(count)]
    return [_points(samples.composed(text, ALPHABET)) for text in texts]


def _points(made: Sample) -> np.ndarray:
    points = np.zeros((len(made.hand), 54, 3), np.float32)
    points[:, RIGHT_HAND:] = made.hand
    seen = made.other[:, 0] > 0
    points[seen, LEFT_HAND:RIGHT_HAND, 1] = made.other[seen, 1:2]
    return points


def score(reader: LetterReader, recordings: Iterable[tuple[np.ndarray, str]], words: Sequence[str], quiet: float) -> str:
    found = first = offered = wrong = letters = count = 0
    for points, made in recordings:
        answers = log_probabilities(reader, points)
        spelled = max(spellings(answers, quiet), key=lambda word: word.evidence, default=None)
        options = closest(answers, spelled, words, quiet) if spelled else []
        count += 1
        letters += len(made)
        wrong += mistakes(spelled.letters if spelled else "", made)
        found += spelled is not None
        first += options[:1] == [made]
        offered += made in options
    return (f"found {found} of {count}, right first {first}, among {OPTIONS} {offered}, "
            f"letters wrong {wrong / max(letters, 1):.0%}")


def abroad(reader: LetterReader, spain: SpelledInSpain, belgium: SpelledInBelgium) -> str:
    """Letters wrong in the words of the people kept for tests, who spelled them for real with the alphabet of their country."""
    wrong, letters = {"Spain": 0, "Belgium": 0}, {"Spain": 0, "Belgium": 0}
    words = [("Spain", SPAIN, spain.points(place), spain.tokens(place))
             for place, part in enumerate(spain.sets) if part != "train"]
    for country, tokens, points, made in words:
        found = read(answers_among(reader, points[:, RIGHT_HAND:], other_hand(points), tokens))
        wrong[country] += mistakes([tokens[answer] for answer in found], made)
        letters[country] += len(made)
    for word in belgium.words:
        if belgium.person(word) in belgium.tested:
            hand, other, made = belgium.sample(word)
            found = read(answers_among(reader, hand, other, BELGIUM))
            wrong["Belgium"] += mistakes([BELGIUM[answer] for answer in found], made)
            letters["Belgium"] += len(made)
    return ", ".join(f"{country} {wrong[country] / letters[country]:.0%} of {letters[country]}" for country in wrong)


def false_words(reader: LetterReader, recordings: Sequence[np.ndarray], quiet: float) -> str:
    seen = sum(bool(spellings(log_probabilities(reader, points), quiet)) for points in recordings)
    return f"{seen} of {len(recordings)}"


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("reader", type=Path)
    parser.add_argument("spelling", type=Path)
    parser.add_argument("signs", type=Path)
    parser.add_argument("avatar", type=Path)
    parser.add_argument("uece", type=Path)
    parser.add_argument("--quiet", type=float, default=QUIET)
    parser.add_argument("--names", type=int, default=200)
    args = parser.parse_args()
    torch.set_num_threads(1)
    reader, left_out = restore(args.reader), set(torch.load(args.reader, weights_only=True)["left_out"])
    folder, words = SignFolder(args.signs), sorted({letters_of(word) for word in spelled_words(WORDS)})
    libras = SpelledInLibras(folder, args.uece)
    if ALPHABET in left_out:
        def samples() -> Samples:
            return gather(args.spelling, folder, args.avatar, args.uece, WORDS, np.random.default_rng(11))

        for speeds in SPEEDS:
            names = names_spelled(samples(), words, args.names, speeds)
            print(f"names, {speeds[0]:.0f} to {speeds[1]:.0f} letters per second:", score(reader, names, words, args.quiet))
        numbers = numbers_made(samples(), left_out, args.names)
        print("numbers taken for a word:", false_words(reader, numbers, args.quiet))
    print("letters wrong in words of other countries:",
          abroad(reader, SpelledInSpain(args.spelling / "spanish.npz"), SpelledInBelgium(folder)))
    new = sorted(person for person in left_out if person.startswith("UECE"))
    spelled = [(spelling_hand_right(points), word) for points, word, person in libras.words if person in new]
    print("CONTA and CPF really spelled:", score(reader, spelled, words, args.quiet))
    if "SIGNBANK" in left_out:
        borrowed = [(spelling_hand_right(points), word) for points, word, _ in libras.borrowed if len(word) > 2]
        print("borrowed words made as one quick sign:", score(reader, borrowed, words, args.quiet))
        others = {name.upper() for name in ("avatar", "minds", "signedu", "synae", "swl", "bim", "usl")}
        signs = [spelling_hand_right(np.asarray(sign.frames, np.float32).reshape(-1, 54, 3))
                 for collection in signs_without_letters(folder, libras.taken, others) for sign in collection]
        print("signs taken for a word:", false_words(reader, signs, args.quiet))
    everybody = {person_of(f"INFORMANTE {number}") for number in range(1, 6)}
    plain, dates = sentences_in_libras(args.uece, everybody - set(new))
    sentences = [spelling_hand_right(np.asarray(frames, np.float32).reshape(-1, 54, 3))
                 for frames in [*plain, *(frames for frames, _ in dates)]]
    print(f"sentences taken for a word (all but {SPELLED_SENTENCE!r}):", false_words(reader, sentences, args.quiet))


if __name__ == "__main__":
    main()
