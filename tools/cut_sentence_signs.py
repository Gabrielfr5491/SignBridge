"""Signs cut out of whole sentences, as more examples for the list of sign_matcher.py.

    python cut_sentence_signs.py signs_folder splitter.pt ../models/libras-sequence.onnx world.npz

In a sentence people sign faster, and the hands come from one sign and leave for the next. A recording of the sign alone
does not show that. LIBRAS-EQT-UECE says which sentence each recording is, the published sentence model says around when
each of its signs was made, and ``sign_splitter.py`` says where that sign starts and ends.

Writes signs_folder/sentences.npy and .json, in the format of ``sign_clips.py``. The list of whole sentences in it teaches
the next splitter how one sign gives way to another (``train_sign_splitter.py --sentences``).
"""

from __future__ import annotations

import argparse
import json
from collections import Counter
from dataclasses import dataclass
from itertools import islice
from pathlib import Path
from typing import Callable, Iterable, Sequence

import numpy as np
import torch

from libras_sequence import resting
from libras_vocabulary import avatar_signs, label_glosses
from sign_clips import corpus, restore_splitter
from sign_matcher import leading_hand_right
from sign_splitter import START, probabilities

NAME = "sentences"
NOTHING = 0  # the token of the frames that belong to no sign
LEAST_SURE = -0.05  # log-probability per frame of the sentence that was asked for
FAINT_START = 0.08  # enough between two signs, because the sentence model already says that there are two
FIRST_START = 0.3
OVER = 0.4  # a sign is over when a frame is less likely than this to be inside one
NEAR = 3  # frames between where a sign was read and where it was seen
SHORTEST, LONGEST = 3, 46
AROUND = 4  # frames kept of the way from the sign before and to the next one

Cut = tuple[str, tuple[int, int]]


@dataclass(frozen=True)
class Sentence:
    text: str
    person: str
    frames: np.ndarray  # leading hand on the right
    signs: list[Cut]  # the ones that were clearly seen, each with its first and last frame
    complete: bool  # that is all of them


def said_at(log_probs: np.ndarray, tokens: Sequence[int]) -> tuple[list[float], float]:
    """The middle of each token in the most likely reading with exactly these ones, and its log-probability per frame."""
    states = np.array([NOTHING, *(state for token in tokens for state in (token, NOTHING))])
    skips = np.array([k > 1 and s != NOTHING and s != states[k - 2] for k, s in enumerate(states)])
    best = np.full(len(states), -np.inf)
    best[:2] = log_probs[0, states[:2]]
    steps = np.zeros((len(log_probs), len(states)), int)
    for t in range(1, len(log_probs)):
        skipped = np.where(skips, np.r_[-np.inf, -np.inf, best[:-2]], -np.inf)
        ways = np.stack([best, np.r_[-np.inf, best[:-1]], skipped])
        steps[t] = ways.argmax(0)
        best = ways.max(0) + log_probs[t, states]
    state = len(states) - 1 - int(best[-2] > best[-1])
    sure = best[state] / len(log_probs)
    path = np.zeros(len(log_probs), int)
    for t in range(len(log_probs) - 1, -1, -1):
        path[t] = state
        state -= steps[t, state]
    return [float(np.flatnonzero(path == 2 * k + 1)[[0, -1]].mean()) for k in range(len(tokens))], float(sure)


def spans(middles: Sequence[float], seen: np.ndarray, first: int, last: int) -> list[tuple[int, int]] | None:
    """First and last frame of each sign, given around when each one was made. ``seen``: what the splitter says.

    None when nothing says where one of them gives way to the next.
    """
    inside, starts = seen.T
    peaks = [t for t in range(first + 1, last) if starts[t] > FAINT_START and starts[t] >= starts[max(0, t - 2) : t + 3].max()]
    begins = [max((t for t in peaks if t <= middles[0] + 2 and starts[t] > FIRST_START), default=first)]
    for before, after in zip(middles, middles[1:]):
        between = [t for t in peaks if before < t <= after + 2]
        if not between:
            return None
        begins.append(max(between, key=lambda t: starts[t]))
    found = []
    for k, (begin, middle) in enumerate(zip(begins, middles)):
        later = [t for t in peaks if t > max(begin, middle) + 1 and (starts[t] > START or t in begins[k + 1 : k + 2])]
        end = min(later, default=last + 1) - 1
        while end > begin + 2 and inside[end] < OVER:
            end -= 1
        found.append((begin, end))
    return found


def cut_signs(frames: np.ndarray, signs: Sequence[str], tokens: dict[str, int], read: Callable[[np.ndarray], np.ndarray],
              split: Callable[[np.ndarray], np.ndarray]) -> list[Cut]:
    """The signs of one sentence that were clearly seen, each with its first and last frame."""
    raised = np.flatnonzero(~resting(frames))
    log_probs = read(frames)
    if len(raised) < 4 or len(log_probs) < 2 * len(signs) + 1:
        return []
    middles, sure = said_at(log_probs, [tokens[sign] for sign in signs])
    found = spans(middles, split(frames), int(raised[0]), int(raised[-1])) if sure > LEAST_SURE else None
    if found is None:
        return []
    times = Counter(found)  # one movement for two words is a clean example of none of them
    return [(sign, (a, b)) for sign, middle, (a, b) in zip(signs, middles, found)
            if times[a, b] == 1 and a - NEAR <= middle <= b + NEAR and SHORTEST <= b - a + 1 <= LONGEST]


def cut_sentences(recordings: Iterable[tuple[np.ndarray, str, str]], tokens: dict[str, int],
                  read: Callable[[np.ndarray], np.ndarray], split: Callable[[np.ndarray], np.ndarray]) -> Iterable[Sentence]:
    """The recordings of a sentence with several signs, all of them known to the sentence model."""
    for frames, text, person in recordings:
        signs = label_glosses(text)
        if len(signs) < 2 or any(sign not in tokens for sign in signs):
            continue
        frames = leading_hand_right(np.asarray(frames, np.float32))
        if found := cut_signs(frames, signs, tokens, read, split):
            yield Sentence(text, person, frames, found, len(found) == len(signs))


def tokens_of_signs(sentences: Iterable[dict]) -> dict[str, int]:
    """The token of each sign in the sentence model, which may have been trained when the sign had another name."""
    today = avatar_signs()
    return {today.get(sign, sign): token for sentence in sentences
            for sign, token in zip(sentence["gloss"].split(" "), sentence["glosses"], strict=True)}


def write(sentences: Iterable[Sentence], folder: Path) -> None:
    stored, clips, whole, place = [], [], [], 0
    for sentence in sentences:
        last = place + len(sentence.frames) - 1
        for sign, (a, b) in sentence.signs:
            clips.append({"sign": sign, "person": sentence.person, "text": sentence.text, "itself": (place + a, place + b),
                          "raised": (max(place, place + a - AROUND), min(last, place + b + AROUND))})
        whole.append({"text": sentence.text, "person": sentence.person, "first": place, "last": last,
                      "signs": len(sentence.signs), "complete": sentence.complete})
        stored.append(sentence.frames.astype(np.float16))
        place = last + 1
    folder.mkdir(parents=True, exist_ok=True)
    np.save(folder / f"{NAME}.npy", np.concatenate(stored))
    (folder / f"{NAME}.json").write_text(json.dumps({"clips": clips, "sentences": whole}, ensure_ascii=False), encoding="utf-8")
    print(f"{NAME}: {len(clips)} recordings of {len({c['sign'] for c in clips})} signs by {len({c['person'] for c in clips})} "
          f"people, from {len(whole)} sentences, {sum(s['complete'] for s in whole)} of them complete", flush=True)


def load(folder: Path) -> list[Sentence]:
    """What ``write`` stored, with the signs in the same order as the recordings that ``SignClips`` finds there."""
    frames = np.load(folder / f"{NAME}.npy", mmap_mode="r")
    kept = json.loads((folder / f"{NAME}.json").read_text(encoding="utf-8"))
    clips, found = iter(kept["clips"]), []
    for sentence in kept["sentences"]:
        first, last = sentence["first"], sentence["last"]
        signs = [(clip["sign"], tuple(place - first for place in clip["itself"])) for clip in islice(clips, sentence["signs"])]
        found.append(Sentence(sentence["text"], sentence["person"], frames[first : last + 1], signs, sentence["complete"]))
    return found


def main() -> None:
    import onnxruntime as ort

    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("folder", type=Path)
    parser.add_argument("splitter", type=Path)
    parser.add_argument("sentence_model", type=Path)
    parser.add_argument("corpus", type=Path)
    args = parser.parse_args()
    torch.set_num_threads(1)
    options = ort.SessionOptions()
    options.intra_op_num_threads = 1
    model = ort.InferenceSession(str(args.sentence_model), options, providers=["CPUExecutionProvider"])
    known = json.loads(model.get_modelmeta().custom_metadata_map["signbridge"])["sentences"]
    splitter = restore_splitter(args.splitter)

    def read(frames: np.ndarray) -> np.ndarray:
        return model.run(None, {"frames": frames[None]})[0][0]

    write(cut_sentences(corpus(args.corpus), tokens_of_signs(known), read, lambda frames: probabilities(splitter, frames)),
          args.folder)


if __name__ == "__main__":
    main()
