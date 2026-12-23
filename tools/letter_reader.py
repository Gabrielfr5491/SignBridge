"""Names and other words spelled with one hand, a letter after the other, as Libras does when a word has no sign.

The network (``train_letter_reader.py``) says for each frame of the camera which letter or digit is being made, or none.
It was trained with CTC, so it learned where the letters are by itself. What it reads has mistakes, as when a person reads
somebody else's spelling, so the words of a list that come closest to it are offered as well. Digits are only recognised so
that a number is not taken for a word. Many of them have the shape of a letter, and a letter made by somebody new is often
taken for one, so words are read as if there were no digits.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Sequence

import numpy as np
import torch
from torch import nn

LETTERS = "ABCDEFGHIJKLMNOPQRSTUVWXYZÇ"
DIGITS = "0123456789"
ANSWERS = LETTERS + DIGITS
NONE = 0  # what the network answers when neither a letter nor a digit is being made; then come ANSWERS
WIDTH, LAYERS = 176, 2
LEFT_HAND, RIGHT_HAND = 12, 33  # where the points of each hand start
FINGERS = [(0, 1, 2, 3, 4), (0, 5, 6, 7, 8), (0, 9, 10, 11, 12), (0, 13, 14, 15, 16), (0, 17, 18, 19, 20)]
BONE_START = [finger[i] for finger in FINGERS for i in range(4)]
BONE_END = [finger[i + 1] for finger in FINGERS for i in range(4)]
INDEX, MIDDLE, LITTLE = 5, 9, 17  # first knuckle of these fingers
SMALLEST = 1e-3

QUIET = 4.0  # how much less the answer "no letter" counts: the network says it too often about people it never saw
GAP = 15  # frames without letters that end a word
FEWEST = 3  # letters: with fewer, a sign was misread more often than a word was spelled
EVIDENCE = 2.0  # frames with a letter that a word has at least, each one counting its probability
NUMBER = 0.7  # part of the letters and digits that are digits: with more than this it is a number
MARGIN = 6  # frames read before the first and after the last letter
OPTIONS = 3  # words offered to the person


def _direction(vector: torch.Tensor) -> torch.Tensor:
    return vector / vector.norm(dim=-1, keepdim=True).clamp_min(SMALLEST)


def other_hand(points: torch.Tensor) -> torch.Tensor:
    """(B, T, 54, 3) to (B, T, 3): whether the left hand is seen, how high it is and how fast. Spelling needs only one."""
    hand = points[:, :, LEFT_HAND:RIGHT_HAND]
    seen = (hand.abs().sum((2, 3)) > 0).to(points.dtype)
    height = torch.where(seen > 0, hand[:, :, 0, 1], -1.5).clamp(-1.5, 1)
    step = (hand[:, 1:, 0, :2] - hand[:, :-1, 0, :2]).norm(dim=-1) * seen[:, 1:] * seen[:, :-1]
    speed = torch.cat([torch.zeros_like(seen[:, :1]), step], 1)
    return torch.stack([seen, height, (5 * speed).clamp(0, 2)], -1)


class LetterFeatures(nn.Module):
    """The shape of the right hand as the camera sees it and as the hand itself sees it, where it is and where it goes."""

    SIZE = 200

    def forward(self, hand: torch.Tensor, other: torch.Tensor) -> torch.Tensor:
        seen = (hand.abs().sum((2, 3)) > 0).to(hand.dtype)
        wrist = hand[:, :, 0]
        shape = hand - hand[:, :, :1]
        size = sum(shape[:, :, knuckle].norm(dim=-1) for knuckle in (MIDDLE, INDEX, LITTLE)).clamp_min(SMALLEST) / 3
        shape = shape / size[:, :, None, None]
        bones = _direction(shape[:, :, BONE_END] - shape[:, :, BONE_START])
        facing = _direction(torch.linalg.cross(shape[:, :, INDEX], shape[:, :, LITTLE]))
        moves = []
        for frames in (1, 3):
            edge = torch.zeros_like(wrist[:, :frames, :2])
            step = ((wrist[:, frames:] - wrist[:, :-frames])[..., :2] * 5).clamp(-3, 3)
            step = step * (seen[:, frames:] * seen[:, :-frames])[:, :, None]
            moves += [torch.cat([step, edge], 1), torch.cat([edge, step], 1)]
        up = _direction(shape[:, :, MIDDLE])
        across = shape[:, :, INDEX] - shape[:, :, LITTLE]
        across = _direction(across - (across * up).sum(-1, keepdim=True) * up)
        itself = shape[:, :, 1:] @ torch.stack([across, up, torch.linalg.cross(across, up)], -1)
        there = seen[:, :, None]
        return torch.cat([
            shape[:, :, 1:].flatten(2) * there, bones.flatten(2) * there, there, *moves, facing * there,
            wrist[..., :2].clamp(-2, 2) * there, other, itself.flatten(2) * there, across * there], 2)


class LetterReader(nn.Module):
    """(B, T, 21, 3) right hand and (B, T, 3) other hand to (B, T, answers) logits, and to the same ones before the LSTM."""

    def __init__(self, answers: int = 1 + len(ANSWERS), width: int = WIDTH, layers: int = LAYERS, dropout: float = 0.2) -> None:
        super().__init__()
        self.features = LetterFeatures()
        self.enter = nn.Linear(LetterFeatures.SIZE, width)
        self.across_time = nn.ModuleList(nn.Sequential(
            nn.Conv1d(width, width, 5, padding=2), nn.GELU(), nn.Dropout(dropout)) for _ in range(2))
        self.norms = nn.ModuleList(nn.LayerNorm(width) for _ in range(3))
        self.memory = nn.LSTM(
            width, width, layers, batch_first=True, bidirectional=True, dropout=dropout if layers > 1 else 0)
        self.dropout = nn.Dropout(dropout)
        self.leave = nn.Linear(2 * width, answers)
        self.leave_early = nn.Linear(width, answers)

    def forward(self, hand: torch.Tensor, other: torch.Tensor) -> tuple[torch.Tensor, torch.Tensor]:
        with torch.no_grad():
            features = self.features(hand, other)
        x = self.enter(features)
        for convolution, norm in zip(self.across_time, self.norms):
            x = x + convolution(norm(x).transpose(1, 2)).transpose(1, 2)
        x = self.norms[2](x)
        return self.leave(self.dropout(self.memory(x)[0])), self.leave_early(x)


class LetterReaderFile(nn.Module):
    """What the site runs: (1, T, 162) to (1, T, 38) log-probabilities of nothing, of each letter and of each digit.

    Letters of other alphabets that the network learned with are left out: here nobody makes them.
    """

    def __init__(self, reader: LetterReader) -> None:
        super().__init__()
        self.reader = reader

    def forward(self, frames: torch.Tensor) -> torch.Tensor:
        points = frames.unflatten(2, (54, 3))
        answers, _ = self.reader(points[:, :, RIGHT_HAND:], other_hand(points))
        return answers[:, :, : 1 + len(ANSWERS)].log_softmax(-1)


@torch.no_grad()
def log_probabilities(reader: LetterReader, frames: np.ndarray) -> np.ndarray:
    """``frames`` has the leading hand on the right."""
    return LetterReaderFile(reader).eval()(torch.from_numpy(np.asarray(frames, np.float32)).reshape(1, -1, 162))[0].numpy()


@dataclass(frozen=True)
class Spelling:
    letters: str  # as they were read
    first: int  # frame of the first letter
    last: int  # of the last one
    evidence: float


def spellings(answers: np.ndarray, quiet: float = QUIET, gap: int = GAP, fewest: int = FEWEST,
              evidence: float = EVIDENCE, number: float = NUMBER) -> list[Spelling]:
    """Where a word was spelled: letters that come soon after one another, with little doubt that they are letters."""
    louder = _without_digits(answers, quiet)
    best = louder.argmax(1)
    runs: list[list[tuple[int, int, int]]] = []  # letters with their first and last frames
    for t, letter in enumerate(best):
        if letter == NONE:
            continue
        if t and best[t - 1] == letter:
            runs[-1][-1] = (*runs[-1][-1][:2], t)
        elif runs and t - runs[-1][-1][2] <= gap:
            runs[-1].append((letter, t, t))
        else:
            runs.append([(letter, t, t)])
    chances = np.exp(answers.astype(np.float64))
    nothing, letters, digits = chances[:, NONE], chances[:, 1 : 1 + len(LETTERS)].sum(1), chances[:, 1 + len(LETTERS) :].sum(1)
    found = []
    for run in runs:
        first, last = run[0][1], run[-1][2]
        there = slice(first, last + 1)
        sure = float((letters[there] / (letters[there] + nothing[there])).sum())
        share = digits[there].sum() / (letters[there] + digits[there]).sum()
        if len(run) >= fewest and sure >= evidence and share <= number:
            found.append(Spelling("".join(LETTERS[letter - 1] for letter, _, _ in run), first, last, sure))
    return found


def _without_digits(answers: np.ndarray, quiet: float) -> np.ndarray:
    louder = answers[:, : 1 + len(LETTERS)].astype(np.float64)
    louder[:, NONE] -= quiet
    return louder


def likelihoods(answers: np.ndarray, words: Sequence[str], quiet: float = QUIET) -> np.ndarray:
    """How well each word, in the letters of ``LETTERS``, explains the whole recording. The best one has 1."""
    louder = _without_digits(answers, quiet)
    chances = np.exp(louder - louder.max(1, keepdims=True))
    longest = max(map(len, words))
    states = np.zeros((len(words), 2 * longest + 1), int)  # no letter, first letter, no letter, second letter...
    for i, word in enumerate(words):
        states[i, 1 : 2 * len(word) : 2] = [LETTERS.index(letter) + 1 for letter in word]
    may_skip = np.zeros(states.shape, bool)  # from one letter to the next one, if they are different
    may_skip[:, 3::2] = states[:, 3::2] != states[:, 1:-2:2]
    here = np.zeros(states.shape)
    here[:, 0] = chances[0, NONE]
    here[:, 1] = chances[0, states[:, 1]]
    for now in chances[1:]:
        before = here
        here = before.copy()
        here[:, 1:] += before[:, :-1]
        here[:, 2:] += before[:, :-2] * may_skip[:, 2:]
        here *= now[states]
    ends = np.array([2 * len(word) for word in words])
    rows = np.arange(len(words))
    total = here[rows, ends] + here[rows, ends - 1]
    return total / max(total.max(), np.finfo(float).tiny)
