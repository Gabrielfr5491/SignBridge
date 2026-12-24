"""The network: it builds the signed sentence by picking, one after the other, signs that some word of the sentence can stand for.

Picking among candidates, instead of writing signs freely, means it cannot invent a sign that has nothing to do with the
sentence, and that it can use signs it hardly saw in training. An encoder reads the words with their candidates; a decoder
scores every candidate, and the end of the sentence, given what was picked before.
"""

from __future__ import annotations

import math
from collections.abc import Callable
from typing import NamedTuple

import torch
from candidates import FEATURES, SLOTS
from dataset import BUCKETS
from torch import nn
from torch.nn import functional as F

FARTHEST = 12  # words between two signs in a row, for the bias; "no word" has a place of its own
IMPOSSIBLE = -1e4
Drop = Callable[[torch.Tensor], torch.Tensor]


class Sentence(NamedTuple):
    """What the encoder leaves ready for every pick."""

    words: torch.Tensor  # [b, n, d]
    places: torch.Tensor  # [b, n + 1, d], place 0 is no word
    signs: torch.Tensor  # [b, n + 1, SLOTS, e]
    keys: torch.Tensor  # [b, (n + 1) * SLOTS, d]
    prior: torch.Tensor  # [b, (n + 1) * SLOTS]
    empty: torch.Tensor  # [b, (n + 1) * SLOTS]
    needed: torch.Tensor  # [b, n + 1], how much leaving the word out should hold the end back


class Attention(nn.Module):
    def __init__(self, size: int, heads: int):
        super().__init__()
        self.heads = heads
        self.query = nn.Linear(size, size)
        self.key_value = nn.Linear(size, 2 * size)
        self.out = nn.Linear(size, size)

    def forward(self, x: torch.Tensor, memory: torch.Tensor, mask: torch.Tensor) -> torch.Tensor:
        b, n, d = x.shape
        query = self.query(x).view(b, n, self.heads, d // self.heads).transpose(1, 2)
        pairs = self.key_value(memory).view(b, memory.shape[1], 2, self.heads, d // self.heads)
        key, value = pairs.permute(2, 0, 3, 1, 4).unbind(0)
        read = F.scaled_dot_product_attention(query, key, value, attn_mask=mask)
        return self.out(read.transpose(1, 2).reshape(b, n, d))


class Block(nn.Module):
    def __init__(self, size: int, heads: int, inner: int, reads_words: bool):
        super().__init__()
        self.own, self.own_norm = Attention(size, heads), nn.LayerNorm(size)
        self.cross = Attention(size, heads) if reads_words else None
        self.cross_norm = nn.LayerNorm(size) if reads_words else None
        self.wide, self.narrow, self.norm = nn.Linear(size, inner), nn.Linear(inner, size), nn.LayerNorm(size)

    def forward(self, x, mask, drop: Drop, words=None, words_mask=None) -> torch.Tensor:
        y = self.own_norm(x)
        x = x + drop(self.own(y, y, mask))
        if self.cross is not None:
            x = x + drop(self.cross(self.cross_norm(x), words, words_mask))
        return x + drop(self.narrow(drop(F.relu(self.wide(self.norm(x))))))


def waves(length: int, size: int) -> torch.Tensor:
    angle = torch.arange(length)[:, None] * torch.exp(torch.arange(0, size, 2) * (-math.log(10000) / size))
    out = torch.zeros(length, size)
    out[:, 0::2], out[:, 1::2] = angle.sin(), angle.cos()
    return out


class Picker(nn.Module):
    def __init__(self, words: int, signs: int, size=256, heads=4, inner=768, readers=3, pickers=2, small=128, dropout=0.1):
        super().__init__()
        self.sizes = {
            "words": words, "signs": signs, "size": size, "heads": heads, "inner": inner, "readers": readers,
            "pickers": pickers, "small": small, "dropout": dropout,
        }  # fmt: skip
        self.size, self.dropout = size, dropout
        self.word = nn.Embedding(words, small, padding_idx=0)
        self.gram = nn.Embedding(BUCKETS, small, padding_idx=0)
        self.shape = nn.Embedding(6, small)
        self.sign = nn.Embedding(signs, small, padding_idx=0)
        for table in (self.word, self.gram, self.shape, self.sign):
            nn.init.normal_(table.weight, std=small**-0.5)
        with torch.no_grad():
            for table in (self.word, self.gram, self.sign):
                table.weight[0] = 0
        self.widen, self.widen_signs = nn.Linear(small, size), nn.Linear(small, size)
        self.widen_features, self.promise = nn.Linear(len(FEATURES), size), nn.Linear(len(FEATURES), 1)
        self.readers = nn.ModuleList(Block(size, heads, inner, False) for _ in range(readers))
        self.pickers = nn.ModuleList(Block(size, heads, inner, True) for _ in range(pickers))
        self.read_norm, self.pick_norm = nn.LayerNorm(size), nn.LayerNorm(size)
        self.key_place, self.key_sign = nn.Linear(size, size), nn.Linear(small, size)
        self.key_features, self.key = nn.Linear(len(FEATURES), size), nn.Linear(size, size)
        self.prior, self.query = nn.Linear(len(FEATURES), 1), nn.Linear(size, size)
        self.end, self.no_word, self.start = (nn.Parameter(torch.randn(size) * 0.02) for _ in range(3))
        self.step = nn.Parameter(torch.zeros(2 * FARTHEST + 2))  # by words between two signs; the last is no word
        self.again = nn.Parameter(torch.zeros(3))  # by how many signs the word already gave
        self.need, self.hold = nn.Linear(size, 1), nn.Parameter(torch.zeros(()))
        self.register_buffer("wave", waves(128, size), persistent=False)
        self._masks: torch.Tensor | None = None

    def drop(self, x: torch.Tensor) -> torch.Tensor:
        """Dropout that takes a random slice of one big mask: drawing new numbers took a third of each step on a CPU."""
        if not self.training or not self.dropout:
            return x
        if self._masks is None:
            self._masks = (torch.rand(1 << 24) >= self.dropout).float() / (1 - self.dropout)
        at = int(torch.randint(0, len(self._masks) - x.numel(), (1,)))
        return x * self._masks[at : at + x.numel()].view(x.shape).to(x.dtype)

    def encode(self, words, letters, shapes, signs, features, mask) -> Sentence:
        """words [b, n], letters [b, n, GRAMS], signs [b, n + 1, SLOTS], features [b, n + 1, SLOTS, f], mask [b, n]"""
        of_signs = self.sign(signs)
        spelled = self.gram(letters).sum(2) / (letters > 0).sum(2, keepdim=True).clamp(min=1).to(of_signs.dtype).sqrt()
        promise = self.promise(features[:, 1:]).squeeze(-1).masked_fill(signs[:, 1:] == 0, IMPOSSIBLE)
        share = promise.softmax(-1).unsqueeze(-1)
        x = self.widen(self.word(words) + spelled + self.shape(shapes)) * 8
        x = x + self.widen_signs((share * of_signs[:, 1:]).sum(2)) * 8 + self.widen_features((share * features[:, 1:]).sum(2))
        x = self.drop(x + self.wave[: words.shape[1]])
        for block in self.readers:
            x = block(x, mask[:, None, None, :], self.drop)
        x = self.read_norm(x)
        places = torch.cat([self.no_word.to(x.dtype).expand(len(x), 1, -1), x], 1)
        keys = self.key_place(places).unsqueeze(2) + self.key_sign(of_signs) * 8 + self.key_features(features)
        needed = torch.sigmoid(self.need(x)).squeeze(-1) * mask
        return Sentence(
            x,
            places,
            of_signs,
            self.key(F.relu(keys)).flatten(1, 2),
            self.prior(features).squeeze(-1).flatten(1),
            (signs == 0).flatten(1),
            torch.cat([torch.zeros_like(needed[:, :1]), needed], 1),
        )

    def decode(self, sentence: Sentence, picked: torch.Tensor, mask: torch.Tensor) -> torch.Tensor:
        """Scores [b, m, (n + 1) * SLOTS + 1] of what comes after each pick; the last score is the end.

        `picked` [b, m] starts with 0 and then has 1 + the place of each pick, counted over all the slots.
        """
        m = picked.shape[1]
        slot = (picked - 1).clamp(min=0)
        place = slot // SLOTS
        x = torch.gather(sentence.places, 1, place[:, :, None].expand(-1, -1, self.size))
        flat = sentence.signs.flatten(1, 2)
        x = x + self.widen_signs(torch.gather(flat, 1, slot[:, :, None].expand(-1, -1, flat.shape[-1]))) * 8
        x = torch.where((picked == 0)[:, :, None], self.start.to(x.dtype), x)
        x = self.drop(x + self.wave[:m])
        before = torch.ones(m, m, dtype=torch.bool).tril()
        for block in self.pickers:
            x = block(x, before, self.drop, sentence.words, mask[:, None, None, :])
        x = self.pick_norm(x)
        scores = torch.bmm(self.query(x), sentence.keys.transpose(1, 2)) / self.size**0.5 + sentence.prior[:, None, :]
        step, again, left = self.order(sentence, picked, place)
        scores = scores + (step + again)[:, :, :, None].expand(-1, -1, -1, SLOTS).flatten(2)
        scores = scores.masked_fill(sentence.empty[:, None, :], IMPOSSIBLE)
        end = (x @ self.end.to(x.dtype)) / self.size**0.5 * 4 - F.softplus(self.hold) * left
        return torch.cat([scores, end[:, :, None]], 2)

    def order(self, sentence: Sentence, picked: torch.Tensor, place: torch.Tensor):
        """What only the places say: how far each word is from the last one that gave a sign, how many signs each word
        already gave, and how much is still to be said."""
        places = torch.arange(sentence.places.shape[1])
        given = (place[:, :, None] == places) & (picked > 0)[:, :, None]
        times = given.int().cumsum(1)
        # A sign that comes from no word does not move the reader.
        last = _last_word(place * (picked > 0))
        apart = (places - last[:, :, None]).clamp(-FARTHEST, FARTHEST) + FARTHEST
        apart = torch.where(places == 0, 2 * FARTHEST + 1, apart)
        left = (sentence.needed[:, None, :] * (times == 0)).sum(-1)
        return self.step[apart], self.again[times.clamp(max=2)], left


def _last_word(place: torch.Tensor) -> torch.Tensor:
    """The last value that is not zero, up to each position."""
    m = place.shape[1]
    seen = ((place > 0) * torch.arange(m))[:, None, :].expand(-1, m, -1)
    latest = seen.masked_fill(torch.ones(m, m, dtype=torch.bool).triu(1), 0).amax(-1)
    return torch.gather(place, 1, latest)
