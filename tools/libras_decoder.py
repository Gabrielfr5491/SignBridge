"""Split a continuous stream into whole known sentences, without needing a pause between them.

The network gives one probability per gloss and frame. This decoder finds the best path through a loop of
known sentences, so where one sentence ends and the next begins comes out of the path itself. It is mirrored
by ``LibrasSentenceDecoder`` in .NET; ``export_libras_sequence.py`` writes the parity fixture for both.
"""

from __future__ import annotations

from dataclasses import dataclass
from typing import Callable, Sequence

import numpy as np

from libras_sequence import BLANK, mirror, raised_hands

WEAKEST_SIGN = 0.2  # every sign of a sentence must have been seen with at least this probability
FOREIGN_SIGN = 0.9  # a sign the sentence does not have, seen above this probability, refuses it
MIN_CONFIDENCE = 0.85  # the site shows nothing less certain than this


@dataclass(frozen=True)
class DecodedSentence:
    sentence: int
    start: int
    end: int  # exclusive
    confidence: float


class SentenceDecoder:
    def __init__(self, sentences: Sequence[Sequence[int]], entry_penalty: float = 6.0,
                 temperature: float = 2.0, weakest_sign: float = 0.0, foreign_sign: float = 1.0) -> None:
        if not sentences or any(not s or BLANK in s for s in sentences):
            raise ValueError("Every sentence needs at least one gloss and no blank.")
        labels, first, last, skip = [], [], [], []
        for sentence in sentences:
            first.append(len(labels))
            for position, token in enumerate(sentence):
                if position:
                    labels.append(BLANK)
                    skip.append(False)
                labels.append(token)
                # Two different glosses may touch; a repeated gloss needs the blank between them.
                skip.append(position > 0 and token != sentence[position - 1])
            last.append(len(labels) - 1)
        self.labels = np.array(labels)
        self.first, self.last = np.array(first), np.array(last)
        self.skip = np.array(skip)
        self.sentences = [tuple(s) for s in sentences]
        self.entry_penalty, self.temperature = entry_penalty, temperature
        self.weakest_sign, self.foreign_sign = weakest_sign, foreign_sign

    def decode(self, log_probs: np.ndarray, margin: float | None = None,
               fading: int | None = None) -> list[DecodedSentence]:
        """Best sequence of complete sentences. An unfinished sentence at the end is not reported.

        With ``margin``, only the leading sentences shared by every path within that log-probability of the
        best one are returned: what follows can still turn "Sim" into "Sim, confirmo".
        ``fading`` is the last gloss already given back: its remaining frames are not a new sign.
        """
        count = len(self.labels)
        path = np.full(count, -np.inf)
        entered = np.zeros(count, np.int64)
        history = np.full(count, -1, np.int64)
        idle, idle_history = 0.0, -1
        residue = 0.0 if fading is not None else -np.inf
        records: list[tuple[int, int, int, int]] = []  # sentence, start, end, previous record
        for t, frame in enumerate(np.asarray(log_probs, np.float64)):
            previous, origin, past = path, entered, history
            from_prior = np.r_[-np.inf, previous[:-1]]
            from_prior[self.first] = idle - self.entry_penalty
            from_skip = np.where(self.skip, np.r_[-np.inf, -np.inf, previous[:-2]][:count], -np.inf)
            choice = np.argmax(np.stack([previous, from_prior, from_skip]), axis=0)
            source = np.maximum(np.arange(count) - choice, 0)
            path = np.choose(choice, [previous, from_prior, from_skip]) + frame[self.labels]
            entered, history = origin[source], past[source]
            fresh = self.first[choice[self.first] == 1]
            entered[fresh], history[fresh] = t, idle_history

            ends = previous[self.last]
            best = int(np.argmax(ends))
            if ends[best] > idle:
                state = self.last[best]
                records.append((best, int(origin[state]), t, int(past[state])))
                idle, idle_history = float(ends[best]), len(records) - 1
            if fading is not None:
                idle = max(idle, residue)
                residue += float(frame[fading])
            idle += float(frame[BLANK])
        if margin is not None:
            limit = max(idle, float(path.max())) - margin
            rivals = {int(h) for h in history[path >= limit]} | ({idle_history} if idle >= limit else set())
            # A path that has just completed a sentence without a blank yet still counts as unfinished.
            chains = [self._chain(records, rival) for rival in rivals]
            agreed = 0
            for group in zip(*chains):
                if len({records[r][0] for r in group}) > 1:
                    break
                agreed += 1
            leader = idle_history if idle >= path.max() else int(history[int(np.argmax(path))])
            chosen = self._chain(records, leader)[:agreed]
        else:
            ends = path[self.last]
            best = int(np.argmax(ends))
            if ends[best] > idle:
                state = self.last[best]
                records.append((best, int(entered[state]), len(log_probs), int(history[state])))
                idle_history = len(records) - 1
            chosen = self._chain(records, idle_history)
        return [
            DecodedSentence(sentence, start, end, self.confidence(log_probs[start:end], sentence))
            for sentence, start, end, _ in (records[r] for r in chosen)
        ]

    @staticmethod
    def _chain(records: list[tuple[int, int, int, int]], record: int) -> list[int]:
        chain = []
        while record >= 0:
            chain.append(record)
            record = records[record][3]
        return chain[::-1]

    def confidence(self, segment: np.ndarray, sentence: int) -> float:
        """Share of this sentence among all known sentences competing for the same frames (0-1).

        Zero when the signs themselves contradict it: a sentence outside the list is often read as its nearest
        neighbour, and then one of the neighbour's signs was never seen or a sign it does not have was.
        """
        if not self.agrees(segment, sentence):
            return 0.0
        count = len(self.labels)
        path = np.full(count, -np.inf)
        lead, tail = 0.0, np.full(len(self.first), -np.inf)
        for frame in np.asarray(segment, np.float64):
            one = np.r_[-np.inf, path[:-1]]
            one[self.first] = lead
            two = np.where(self.skip, np.r_[-np.inf, -np.inf, path[:-2]][:count], -np.inf)
            tail = np.maximum(tail, path[self.last]) + frame[BLANK]
            path = np.maximum(np.maximum(path, one), two) + frame[self.labels]
            lead += float(frame[BLANK])
        ends = np.maximum(tail, path[self.last])
        return float(1.0 / np.exp((ends - ends[sentence]) / self.temperature).sum()) if np.isfinite(ends[sentence]) else 0.0

    def agrees(self, segment: np.ndarray, sentence: int) -> bool:
        """Every sign was seen, in order, at least once with some conviction, and no other sign with a lot."""
        glosses = self.sentences[sentence]
        probabilities = np.exp(np.asarray(segment, np.float64))
        others = np.ones(probabilities.shape[1], bool)
        others[[BLANK, *glosses]] = False
        if others.any() and probabilities[:, others].max() > self.foreign_sign:
            return False
        weakest = np.r_[1.0, np.zeros(len(glosses))]  # best possible weakest peak after the first n signs
        for frame in probabilities:
            weakest[1:] = np.maximum(weakest[1:], np.minimum(weakest[:-1], frame[list(glosses)]))
        return bool(weakest[-1] >= self.weakest_sign)


class StreamingTranslator:
    """Feeds camera frames in order and gives back each sentence once no competing reading is left.

    With ``pause``, that many frames in a row with both hands lowered also end the turn. At 0, "Sim" waits for as
    long as "Sim, confirmo" is possible, which is until the person signs again or the window runs out.
    """

    CONTEXT = 32  # frames the network sees to each side of an output
    HAND_MEMORY = 0.995  # how much of the evidence about the leading hand is left after each one-handed frame
    LEFT_HANDED = -5  # frames of advantage of the left hand that make a person left-handed

    def __init__(self, network: Callable[[np.ndarray], np.ndarray], decoder: SentenceDecoder, margin: float = 5.0,
                 lookahead: int = 8, stride: int = 4, window: int = 240, pause: int = 6) -> None:
        self.network, self.decoder = network, decoder
        self.margin, self.lookahead, self.stride, self.window = margin, lookahead, stride, window
        self.pause = pause
        self._clear()

    def _clear(self) -> None:
        self.frames: list[np.ndarray] = []
        self.fading: int | None = None
        self.begin = 0  # first frame of the buffer that does not belong to a sentence already given back
        self.pending = 0
        self.lowered = 0  # latest frames in a row with both hands lowered
        self.signing = False  # a hand was up since the last pause
        self.leading = 0.0  # frames the right hand signed alone minus those of the left hand, the latest counting more

    def push(self, frame: np.ndarray) -> list[DecodedSentence]:
        self.frames.append(frame)
        self.pending += 1
        left, right = raised_hands(frame[None])[0]
        if left != right:
            self.leading = self.leading * self.HAND_MEMORY + (1 if right else -1)
        if self.pause:
            self.lowered = 0 if left or right else self.lowered + 1
            self.signing |= self.lowered == 0
            if self.signing and self.lowered >= self.pause:
                self.signing = False
                return self._advance(ended=True)
        return self._advance(ended=False) if self.pending >= self.stride else []

    def finish(self) -> list[DecodedSentence]:
        found = self._advance(ended=True)
        self._clear()
        return found

    def _advance(self, ended: bool) -> list[DecodedSentence]:
        self.pending = 0
        if len(self.frames) <= self.begin:
            return []
        frames = np.stack(self.frames)
        # Everyone in the training data leads with the right hand, so a left-handed person is read in a mirror.
        log_probs = self.network(mirror(frames) if self.leading < self.LEFT_HANDED else frames)[self.begin :]
        # The newest outputs change while their right context is missing, so they do not vote yet.
        usable = log_probs if ended else log_probs[: max(0, len(log_probs) - self.lookahead)]
        ready = self.decoder.decode(usable, None if ended else self.margin, self.fading) if len(usable) else []
        if not ready and len(self.frames) - self.begin > self.window:
            # Out of room with readings still competing: give the oldest sentence of the best one, not silence.
            ready = self.decoder.decode(usable, fading=self.fading)[:1]
        if ready:
            self.begin += ready[-1].end
            self.fading = int(self.decoder.labels[self.decoder.last[ready[-1].sentence]])
        self.begin = max(self.begin, len(self.frames) - self.window)
        drop = max(0, self.begin - self.CONTEXT)
        del self.frames[:drop]
        self.begin -= drop
        return ready
