"""The avatar's pack of movements: tools/avatar_signs/build.py."""

from __future__ import annotations

import json
import sys
from pathlib import Path

import pytest

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / "tools" / "avatar_signs"))


def test_a_movement_is_kept_once_with_all_its_names():
    """The dictionary has some movements in two files, TER and TENHO, that only turn out to be equal on our avatar."""
    pytest.importorskip("simplemma")
    pytest.importorskip("wordfreq")
    from build import packed

    index, blob = packed([(["TER", "HAVER"], b"have"), (["CASA"], b"house"), (["TENHO"], b"have")])
    assert index == {"TER": (0, 4), "HAVER": (0, 4), "CASA": (4, 5), "TENHO": (0, 4)}
    assert blob == b"havehouse"


def test_the_pack_of_the_site_has_no_movement_twice():
    pack = ROOT / "models" / "avatar-signs"
    blob = (pack / "signs.bin").read_bytes()
    places = {tuple(place) for place in json.loads((pack / "signs.json").read_text(encoding="utf-8"))["signs"].values()}
    assert len({blob[start : start + size] for start, size in places}) == len(places)
    assert sum(size for _, size in places) == len(blob)
