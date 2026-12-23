"""Made-up recordings in the files that the tools of the letter reader open. Each letter is a hand of its own."""

from __future__ import annotations

import json
from collections import Counter
from pathlib import Path
from typing import NamedTuple

import numpy as np

from letter_reader import ANSWERS, LETTERS, RIGHT_HAND
from spelled_clips import PICTURES, SAME_IN_SPAIN, SPELLED_SENTENCE, Letter, hands_of, save_letters, spelled_table

COLLECTIONS = ("avatar", "signbank", "minds", "signedu", "synae", "swl", "bim", "usl")
WRIST = np.array([-0.4, 0.1, -0.3])


class Folder(NamedTuple):
    spelling: Path
    signs: Path
    avatar: Path
    uece: Path


def hand_of(letter: str, size: float = 0.1) -> np.ndarray:
    """(21, 3)"""
    directions = np.array([0, 1, 0]) + 0.5 * np.random.default_rng(ANSWERS.index(letter)).normal(size=(20, 3))
    directions /= np.linalg.norm(directions, axis=1, keepdims=True)
    return hands_of(directions[None], np.full((1, 20), size), WRIST[None])[0]


def spelling(word: str, frames: int = 3) -> np.ndarray:
    """(T, 54, 3): somebody holds each letter for some frames, with the right hand."""
    points = np.zeros((frames * len(word), 54, 3), np.float32)
    points[:, 0], points[:, 1] = (0.5, 0, 0), (-0.5, 0, 0)
    points[:, RIGHT_HAND:] = np.repeat([hand_of(letter) for letter in word], frames, 0)
    return points


def signing(seed: int, count: int = 90) -> np.ndarray:
    """(T, 54, 3): the hand goes around."""
    rng = np.random.default_rng(seed)
    points = spelling(LETTERS[seed % 27], count)
    points[:, RIGHT_HAND:] += np.cumsum(rng.normal(0, 0.01, (count, 1, 3)), 0)
    return points


def _write_clips(folder: Path, name: str, clips: list[dict], recordings: list[np.ndarray]) -> None:
    (folder / f"{name}.json").write_text(json.dumps({"clips": clips}), encoding="utf-8")
    np.save(folder / f"{name}.npy", np.concatenate(recordings).reshape(-1, 162))


def _signs(folder: Path) -> None:
    """Of each collection, every clip that spelled_in_libras.tsv names and one sign more by the same people."""
    rows = spelled_table()
    for name in COLLECTIONS:
        wanted = Counter({"CASA GRANDE": 3})
        for row in rows:
            if row["collection"] == name:
                wanted[row["name"]] = max(wanted[row["name"]], 1 if row["take"] == "*" else int(row["take"]))
        signs = [sign for sign, takes in wanted.items() for _ in range(takes)]
        clips = [{"sign": sign, "person": name.upper() if name in ("avatar", "signbank", "synae") else f"{name.upper()} {place % 2}",
                  "raised": [90 * place, 90 * place + 89]} for place, sign in enumerate(signs)]
        _write_clips(folder, name, clips, [signing(place) for place in range(len(signs))])


def _belgium(folder: Path) -> None:
    """Six people say one spelled word in the middle of a conversation."""
    words = ["MARIE", "PAUL", "LUC", "ANNA", "EVA", "LEON"]
    talks = [np.concatenate([signing(seed), spelling(word, 5), signing(seed + 9)]) for seed, word in enumerate(words)]
    ends = np.r_[0, np.cumsum([len(talk) for talk in talks])].tolist()
    recordings = [{"person": f"LSFB {place}", "first": ends[place], "last": ends[place + 1] - 1,
                   "signs": [[90, 89 + 5 * len(word), f"FS:{word}"]]} for place, word in enumerate(words)]
    (folder / "lsfb.json").write_text(json.dumps({"recordings": recordings}), encoding="utf-8")
    np.save(folder / "lsfb.npy", np.concatenate(talks).reshape(-1, 162))


def _recordings(path: Path, recordings: list[np.ndarray], **names: list) -> None:
    np.savez(path, frames=np.concatenate(recordings).reshape(-1, 162), ends=np.cumsum([len(one) for one in recordings]),
             **{name: np.array(values) for name, values in names.items()})


def write_folder(folder: Path) -> Folder:
    paths = Folder(folder / "spelling", folder / "signs", folder / "avatar.npz", folder / "uece.npz")
    paths.spelling.mkdir()
    paths.signs.mkdir()
    _signs(paths.signs)
    _belgium(paths.signs)
    _recordings(paths.avatar, [spelling(letter, 20) for letter in ANSWERS], names=list(ANSWERS))
    takes = Counter()
    for row in spelled_table():
        if row["collection"] == "uece":
            takes[row["name"]] = max(takes[row["name"]], int(row["take"]))
    said = [(SPELLED_SENTENCE, signer) for signer, count in takes.items() for _ in range(count)]
    said += [(sentence, signer) for signer in takes for sentence in ("Bom dia", "Pague no dia 10", "Envie o pix")]
    _recordings(paths.uece, [signing(place) for place in range(len(said))],
                sentences=[sentence for sentence, _ in said], signers=[signer for _, signer in said])
    words = ["MADRID", "LUNA", "FARO", "VIGO"]
    _recordings(paths.spelling / "spanish.npz", [spelling(word, 6) for word in words], words=words,
                people=["p1@lex40", "p2@lex40", "p3@lex40", "p1@lex40"], sets=["train", "train", "test", "train"], speeds=[30] * 4)

    def made(letters: str, person: str, size: float) -> dict:
        return {letter: {person: [Letter(np.repeat(hand_of(letter, size)[None], 3, 0), WRIST.astype(np.float32), False)]}
                for letter in letters}

    save_letters(paths.spelling / "alphabet.npz", made(LETTERS, "SYNAE", 0.09))
    save_letters(paths.spelling / "pictures.npz", made("ABCDEILO", PICTURES, 0.12))
    abroad = [made("".join(sorted(SAME_IN_SPAIN)), person, size) for person, size in (("p1@lex40", 0.1), ("p3@lex40", 0.11))]
    save_letters(paths.spelling / "cut-abroad.npz", {letter: {**abroad[0][letter], **abroad[1][letter]} for letter in abroad[0]})
    save_letters(paths.spelling / "cut-libras.npz", made("CONTAPF", "UECE 4", 0.1))
    return paths
