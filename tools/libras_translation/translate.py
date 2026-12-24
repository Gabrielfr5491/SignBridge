"""Says Portuguese sentences with signs, by beam search over the trained network, and checks that nothing important was lost.

    python tools/libras_translation/translate.py --model model.pt --lexicon lexicon.pkl "Você tem febre?"
"""

from __future__ import annotations

import argparse
import json
import pickle
from collections.abc import Sequence
from dataclasses import dataclass
from pathlib import Path

import numpy as np
import torch
import wordfreq
from accents import Accents
from candidates import LONGEST, LONGEST_PHRASE, SLOTS, Candidates, Dictionary, normal, read_expressions, words_of
from corpus import Movements
from dataset import GRAMS, Row, Vocabulary, grams, rows_of, shape
from kept import Seen, droppable
from musts import denies, fullest, musts, shoulds, without_invented_negations, without_invented_speaker
from picker import Picker
from senses import read_senses
from sentence_parts import parts
from text_tokens import fold, tokens
from word_forms import lemma

CACHE = Path.home() / ".cache/signbridge-avatar-signs"
BEAM = 3
INSISTENCE = 4.0  # what it costs to go past something that has to be said
WIDER = 8  # translations kept by the search that insists: with 3, what has to be said often comes too late
LENGTH_PENALTY = 0.7
COMMON_WORDS = 120_000
ANYWHERE = 1000  # the part of what comes from no word


@dataclass(frozen=True)
class Pick:
    """One sign: the word it comes from (0 is no word), and what is shown (a movement, a number or a spelled word).

    `words` is how many words, from that one on, the sign stands for: more than one only for an expression.
    """

    place: int
    slot: int
    name: str
    movement: int | None
    words: int = 1


@dataclass
class Translation:
    """`complete` says that numbers, names, negations and the question word are all there, and `dropped` how many of the
    other words that people nearly always sign are not."""

    tokens: list[str]
    picks: list[Pick]
    score: float
    complete: bool
    dropped: int = 0

    @property
    def names(self) -> list[str]:
        return [pick.name for pick in self.picks]


class Translator:
    """`words` are the ones whose candidates go to the site, and `seen` how often people signed each one (`kept.py`)."""

    def __init__(self, net: Picker, vocabulary: Vocabulary, candidates: Candidates, words: set[str], seen: Seen):
        self.net, self.vocabulary, self.candidates, self.words = net.eval(), vocabulary, candidates, words
        self.accents = Accents.of_words(words)
        of_name = candidates.dictionary.by_word
        self.droppable = droppable(words, seen, {word for word in words if {word.upper(), lemma(word).upper()} & of_name.keys()})

    @classmethod
    def load(cls, model: Path, lexicon: Path, pack: Path | None = None) -> Translator:
        """With `pack`, the list of the avatar's signs, only what the avatar can sign."""
        saved = torch.load(model)
        net = Picker(**saved["sizes"])
        net.load_state_dict(saved["weights"])
        with open(lexicon, "rb") as file:
            data = pickle.load(file)  # written by prepare_translation.py on this machine
        movements = Movements.load(CACHE)
        available = None
        if pack:
            available = {movements.of_name[name] for name in json.loads(pack.read_text(encoding="utf-8"))["signs"]}
        dictionary = Dictionary(movements, data["uses"], data["names"])
        senses = read_senses(movements, LONGEST_PHRASE)
        candidates = Candidates(data["tables"], dictionary, read_expressions(movements), available, senses)
        words = {normal(word) for word in wordfreq.top_n_list("pt", COMMON_WORDS) if word.isalpha()}
        words |= {word.lower() for word in dictionary.by_word} | set(data["vocabulary"].words)
        words |= {word for word in data["tables"].form if word and word.isalpha()}
        return cls(net, data["vocabulary"], candidates, words, data["seen"])

    @torch.no_grad()
    def __call__(self, sentences: Sequence[str], beam: int = BEAM, together: int = 48) -> list[list[Translation]]:
        """The best translations of each sentence: the complete ones first, then the ones that drop less, and then by score."""
        read = [self.accents.restore(tokens(sentence)[:LONGEST]) for sentence in sentences]
        out: list[list[Translation]] = [[] for _ in sentences]
        order = sorted((i for i, words in enumerate(read) if words), key=lambda i: len(read[i]))
        # When the best translation leaves something out, a second search makes that expensive.
        for insistence, width in ((0.0, beam), (INSISTENCE, max(beam, WIDER))):
            order = [i for i in order if not (out[i] and out[i][0].complete and not out[i][0].dropped)]
            for start in range(0, len(order), together):
                group = order[start : start + together]
                for i, found in zip(group, self._search([read[i] for i in group], width, insistence)):
                    out[i] = sorted(found + out[i], key=_loss)
        return out

    def rows(self, words: list[str]) -> list[Row]:
        options = without_invented_speaker(words, without_invented_negations(words, self.candidates.of_sentence(words)))
        return rows_of(words, fullest(words, options), self.vocabulary.signs, self.candidates.with_sense(words))

    def _search(self, sentences: list[list[str]], beam: int, insistence: float) -> list[list[Translation]]:
        found = [self.rows(words) for words in sentences]
        needed = [musts(words, rows) for words, rows in zip(sentences, found)]
        never = [len(one) for one in needed]
        needed = [one + shoulds(words, rows, self.droppable) for one, words, rows in zip(needed, sentences, found)]
        inputs = self._inputs(sentences, found)
        mask = inputs[-1]
        sentence = self.net.encode(*inputs)
        sentence = type(sentence)(*(part.repeat_interleave(beam, 0) for part in sentence))
        b, n = mask.shape
        mask, last = mask.repeat_interleave(beam, 0), (n + 1) * SLOTS
        scores = torch.full((b, beam), -1e9)
        scores[:, 0] = 0
        picked = torch.zeros(b * beam, 1, dtype=torch.long)
        done = torch.zeros(b * beam, dtype=torch.bool)
        need = torch.zeros(b, max(map(len, needed)), last + 1, dtype=torch.bool)  # which picks say each thing
        until = torch.zeros(need.shape[:2], dtype=torch.long)  # the last word that can say it
        for i, one in enumerate(needed):
            for j, picks in enumerate(one):
                need[i, j, list(picks)] = True
                until[i, j] = max(picks) // SLOTS
        always = (torch.arange(need.shape[1]) < torch.tensor(never)[:, None]).repeat_interleave(beam, 0)
        need = need.repeat_interleave(beam, 0)
        # Going past the word, to a later one or to the end, costs; saying it after all gives that back.
        passes = (torch.arange(last + 1) // SLOTS > until.repeat_interleave(beam, 0)[:, :, None]) & ~need
        left = need.any(2)
        paid = torch.zeros_like(left)
        # A part of the sentence that denies something comes after the ones before it and is over when a later one starts.
        part, negative = (one.repeat_interleave(beam, 0) for one in _order(sentences, found, last + 1))
        latest, denied = torch.full((2, b * beam), -1)
        last_no, last_yes = (
            torch.where(need & which[:, None], part[:, None], -1).amax(2)[:, :, None] for which in (negative, ~negative)
        )
        for _ in range(int(n * 1.3) + 3):
            chance = self.net.decode(sentence, picked, mask)[:, -1].float()
            said = torch.zeros(b * beam, last + 2, dtype=torch.bool).scatter_(1, picked, True)[:, 1:]
            here = torch.where(part == ANYWHERE, -1, part)
            closed = said | ((latest[:, None] > part) & (negative | (denied[:, None] >= part)))
            if insistence:  # nothing may come that makes it too late for what has to be said
                then = torch.maximum(latest[:, None], here)[:, None]
                no = torch.maximum(denied[:, None], torch.where(negative, here, -1))[:, None]
                late = (then > last_no) & (then > last_yes) & (no >= last_yes)
                closed |= ((left & always)[:, :, None] & ~need & late).any(1)
            chance = chance.masked_fill(closed, -1e9).log_softmax(-1)
            if insistence:
                cost = ((left & ~paid)[:, :, None] & passes).sum(1) - ((left & paid)[:, :, None] & need).int().sum(1)
                chance = chance - insistence * cost
                chance[:, last].masked_fill_((left & always).any(1), -1e9)
            chance[done] = -1e9
            chance[done, last] = 0
            scores, best = (scores.view(-1, 1) + chance).view(b, -1).topk(beam, 1)
            source = (best // (last + 1) + torch.arange(b)[:, None] * beam).view(-1)
            place = (best % (last + 1)).view(-1)
            picked = torch.cat([picked[source], torch.where(place == last, 0, place + 1)[:, None]], 1)
            chosen = place[:, None, None].expand(-1, need.shape[1], 1)
            paid = paid[source] | passes.gather(2, chosen)[:, :, 0]
            left = left[source] & ~need.gather(2, chosen)[:, :, 0]
            now = here.gather(1, place[:, None])[:, 0]
            latest = torch.maximum(latest[source], now)
            denied = torch.where(negative.gather(1, place[:, None])[:, 0], torch.maximum(denied[source], now), denied[source])
            done = done[source] | (place == last)
            if done.all():
                break
        length = (picked > 0).sum(1).view(b, beam) + 1
        scores = scores / length.float() ** LENGTH_PENALTY
        out = []
        for i, words in enumerate(sentences):
            options = []
            for j in range(beam):
                places = [at - 1 for at in picked[i * beam + j, 1:].tolist() if at]
                if scores[i, j] > -1e6:
                    lost = [not picks.intersection(places) for picks in needed[i]]
                    complete, dropped = not any(lost[: never[i]]), sum(lost[never[i] :])
                    picks = self._picks(words, found[i], places)
                    options.append(Translation(words, picks, float(scores[i, j]), complete, dropped))
            out.append(sorted(options, key=lambda option: (*_loss(option), -option.score)))
        return out

    def _inputs(self, sentences: list[list[str]], found: list[list[Row]]):
        b, n = len(sentences), max(map(len, sentences))
        words, shapes = np.zeros((b, n), np.int64), np.zeros((b, n), np.int64)
        letters, mask = np.zeros((b, n, GRAMS), np.int64), np.zeros((b, n), bool)
        signs = np.zeros((b, n + 1, SLOTS), np.int64)
        features = np.zeros((b, n + 1, SLOTS, found[0][0].features.shape[1]), np.float32)
        for i, sentence in enumerate(sentences):
            size = len(sentence)
            words[i, :size] = [self.vocabulary.words.get(normal(word), 0) for word in sentence]
            shapes[i, :size] = [shape(word, at) for at, word in enumerate(sentence)]
            letters[i, :size] = [grams(normal(word)) for word in sentence]
            mask[i, :size] = True
            signs[i, : size + 1] = [row.ids for row in found[i]]
            features[i, : size + 1] = [row.features / np.float32(255) for row in found[i]]
        return tuple(map(torch.from_numpy, (words, letters, shapes, signs, features, mask)))

    @staticmethod
    def _picks(words: list[str], found: list[Row], places: list[int]) -> list[Pick]:
        out = []
        for at in places:
            place, slot = divmod(at, SLOTS)
            option = found[place].options[slot]
            if option:
                out.append(Pick(place, slot, option.name, option.movement, max(1, words_of(option))))
            else:
                word = words[place - 1]
                out.append(Pick(place, slot, "1" if word.lower() in {"um", "uma"} else fold(word).upper(), None))
        return out


def _order(sentences: list[list[str]], found: list[list[Row]], size: int) -> tuple[torch.Tensor, torch.Tensor]:
    """For each pick, the part of the sentence its word is in, and whether its sign denies something."""
    part = torch.full((len(sentences), size), ANYWHERE)
    negative = torch.zeros(len(sentences), size, dtype=torch.bool)
    for i, words in enumerate(sentences):
        for number, (first, end) in enumerate(parts([word.lower() for word in words])):
            part[i, (first + 1) * SLOTS : (end + 1) * SLOTS] = number
        for place, of_word in enumerate(found[i]):
            for slot, option in enumerate(of_word.options):
                negative[i, place * SLOTS + slot] = option is not None and denies(option.name)
    return part, negative


def _loss(one: Translation) -> tuple[bool, int]:
    return not one.complete, one.dropped


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--lexicon", type=Path, required=True)
    parser.add_argument("--pack", type=Path)
    parser.add_argument("sentences", nargs="+")
    args = parser.parse_args()
    translator = Translator.load(args.model, args.lexicon, args.pack)
    for sentence, found in zip(args.sentences, translator(args.sentences)):
        print(sentence, "→", " ".join(found[0].names))


if __name__ == "__main__":
    main()
