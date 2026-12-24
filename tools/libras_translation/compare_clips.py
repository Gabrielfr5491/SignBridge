"""Finds names that `Movements` takes for the same movement, by the size and the duration of the clip, and that are not.

    python tools/libras_translation/compare_clips.py

One in 250 is wrong: RG and HIPOPÓTAMO have clips of the same size. Writes different_movements.txt, that `Movements` reads:
each line has names that show one movement of their own. Compares the clips that `tools/avatar_signs/build.py` downloaded.
"""

from __future__ import annotations

import json
from pathlib import Path

import numpy as np
from corpus import DIFFERENT, Movements

CACHE = Path.home() / ".cache/signbridge-avatar-signs"
ROUNDING = 1e-3


def movements_in(clips: list[Path]) -> list[int]:
    """A number for the movement of each clip. Two clips of one movement differ only by rounding."""
    if len(clips) == 1:
        return [0]
    seen: list[dict[str, list[float]]] = []
    numbers = []
    for clip in clips:
        tracks = {track["name"]: track["values"] for track in json.loads(clip.read_text(encoding="utf-8"))["tracks"]}
        number = next((i for i, other in enumerate(seen) if _equal(tracks, other)), len(seen))
        if number == len(seen):
            seen.append(tracks)
        numbers.append(number)
    return numbers


def _equal(tracks: dict[str, list[float]], others: dict[str, list[float]]) -> bool:
    return tracks.keys() == others.keys() and all(
        len(values) == len(others[name]) and np.abs(np.subtract(values, others[name])).max(initial=0) < ROUNDING
        for name, values in tracks.items()
    )


def main() -> None:
    files = {
        name: CACHE / clip["file"].replace("/", "__")
        for name, clip in json.loads((CACHE / "manifest.json").read_text(encoding="utf-8"))["clips"].items()
    }
    together: dict[int, list[str]] = {}
    for name, movement in Movements.load(CACHE, different=None).of_name.items():
        if files[name].exists():
            together.setdefault(movement, []).append(name)
    apart = []
    for names in together.values():
        numbers = movements_in([files[name] for name in names])
        apart += [[name for name, of in zip(names, numbers) if of == number] for number in range(1, max(numbers) + 1)]
    DIFFERENT.write_text("".join(" ".join(names) + "\n" for names in sorted(apart)), encoding="utf-8")
    print(f"{len(apart)} movements that looked like others, among {len(together)}")


if __name__ == "__main__":
    main()
