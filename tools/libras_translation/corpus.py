"""VLibrasBD, by LAViD-UFPB (CC BY-SA 4.0): Portuguese sentences and the signs people chose for each one.

The signs carry the names of the VLibras dictionary, where many names share one movement (GRANDE and GRANDES, MARCAR&AGENDAR
and AGENDAR). Everything here compares movements, because that is what the person watching sees.
"""

from __future__ import annotations

import csv
import hashlib
import json
import re
import urllib.parse
import urllib.request
import zlib
from collections.abc import Iterable, Iterator
from dataclasses import dataclass
from pathlib import Path

from word_forms import base_forms

DICTIONARY = "PM-Monte/libras-livre-sinais"
REVISION = "e4d6db7cb993c70c51722b943be5c868ee8d5600"
DIFFERENT = Path(__file__).with_name("different_movements.txt")
DIRECTION = re.compile(r"([123][SP])_(.+)_([123][SP])")
TALK = re.compile(
    r"\b(eu|você|vocês|nós|me|te|meu|minha|seu|sua|posso|pode|quero|quer|preciso|precisa|tenho|tem|estou|está|vou|vai|"
    r"por favor|obrigad[oa]|desculpe|qual|quem|onde|quando|quanto|como|o que|por que)\b",
    re.IGNORECASE,
)


@dataclass(frozen=True)
class Pair:
    text: str
    signs: tuple[str, ...]
    government: bool

    @property
    def kind(self) -> str:
        if self.government:
            return "government"
        return "conversation" if len(self.text.split()) <= 12 and TALK.search(self.text) else "other"


def read(path: Path) -> list[Pair]:
    pairs: dict[str, Pair] = {}
    with open(path, encoding="utf-8", newline="") as file:
        for row in csv.DictReader(file):
            text = " ".join(row["pt-br"].split())
            signs = tuple(sign for sign in row["libras-gloss"].split() if not sign.startswith("["))
            if text and signs and text not in pairs:
                pairs[text] = Pair(text, signs, row["is_government_source"].strip().lower() in {"true", "1", "yes"})
    return list(pairs.values())


def for_test(text: str) -> bool:
    """A tenth of the sentences, chosen by the text itself: two copies that differ in punctuation stay on the same side."""
    plain = re.sub(r"\W+", " ", text.lower()).strip()
    return int(hashlib.sha256(plain.encode()).hexdigest(), 16) % 10 == 0


def fold_of(text: str, folds: int) -> int:
    return zlib.crc32(text.encode()) % folds


class Movements:
    """Which names of the dictionary show the same movement."""

    def __init__(self, keys: dict[str, list], different: Iterable[Iterable[str]] = ()):
        """`different` groups names that have the key of others and yet a movement of their own."""
        apart = {name: group for group, names in enumerate(different) for name in names}
        ids: dict[tuple, int] = {}
        self.of_name = {name: ids.setdefault((*key, apart.get(name)), len(ids)) for name, key in keys.items()}

    @classmethod
    def load(cls, cache: Path, different: Path | None = DIFFERENT) -> Movements:
        path = cache / "movement.json"
        if not path.exists():
            path.write_text(json.dumps(movement_keys(cache), ensure_ascii=False), encoding="utf-8")
        lines = different.read_text(encoding="utf-8").splitlines() if different else []
        return cls(json.loads(path.read_text(encoding="utf-8")), [line.split() for line in lines])

    def __getitem__(self, name: str) -> int | None:
        """The movement of a name. One that the dictionary does not have counts as the plain verb, for a direction, or as the
        base form of the word: VELHA is VELHO, and LEU is LER."""
        verb = re.sub(r"(?<=.)_[123][SP]$", "", re.sub(r"^[123][SP]_(?=.)", "", name))
        for known in (name, verb):
            if known in self.of_name:
                return self.of_name[known]
        if len(name) < 4 or not name.isalpha():
            return None
        return next((self.of_name[form.upper()] for form in base_forms(name.lower()) if form.upper() in self.of_name), None)


def movement_keys(cache: Path) -> dict[str, list]:
    """Tells equal movements without downloading 23,360 clips: two of them have the same size, once the bytes of the name
    are taken away, and the same duration. `compare_clips.py` finds the few that are different all the same."""
    manifest_url = f"https://huggingface.co/datasets/{DICTIONARY}/resolve/{REVISION}/manifest.json"
    manifest_path = cache / "manifest.json"
    if not manifest_path.exists():
        with urllib.request.urlopen(manifest_url, timeout=60) as reply:
            manifest_path.write_bytes(reply.read())
    clips = json.loads(manifest_path.read_text(encoding="utf-8"))["clips"]
    sizes = dict(_clip_sizes())
    return {
        name: [sizes[clip["file"]] - len(name.encode()), clip["duration"]]
        for name, clip in clips.items()
        if clip["file"] in sizes
    }


def _clip_sizes() -> Iterator[tuple[str, int]]:
    url = f"https://huggingface.co/api/datasets/{DICTIONARY}/tree/{REVISION}/clips?recursive=true&limit=1000"
    while url:
        with urllib.request.urlopen(url, timeout=60) as reply:
            yield from ((item["path"], item["size"]) for item in json.load(reply) if item["type"] == "file")
            following = re.search(r'<([^>]+)>;\s*rel="next"', reply.headers.get("Link") or "")
        url = following[1] if following else None


def movements_of(signs: Iterable[str], movements: Movements) -> list[int]:
    return [movement for movement in (movements[sign] for sign in signs if not sign.isdigit()) if movement is not None]
