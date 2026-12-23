"""Turn two open sets of isolated Libras signs into corpora for train_sign_matcher.py.

    python extract_open_signs.py synae videos_folder holistic_landmarker.task synae.npz
    python extract_open_signs.py signedu deteccoes_videos.pkl signedu.npz

Synae (IFCE, CC BY 4.0): the videos of the records in SYNAE_RECORDS on Zenodo, one folder per record. The file name is
the meaning. Almost every sign was recorded once.
SignEdu-LIBRAS (UNIP, CC BY 4.0, https://zenodo.org/records/24954075): 12 greetings by one person, already as
coordinates. Only the leading hand is there and the arms have no depth.

Only coordinates are kept, and they stay out of Git (tools/data/ is ignored).
"""

from __future__ import annotations

import argparse
import pickle
from concurrent.futures import ProcessPoolExecutor
from functools import partial
from pathlib import Path
from typing import Iterable

import numpy as np

from extract_uece_landmarks import extract_video
from libras_sequence import mirror, resample_to_fps
from libras_vocabulary import avatar_signs, avatar_words

SYNAE_RECORDS = (20724652, 20724677, 20724714, 20724807, 20725165, 20725204, 20725227, 20725250, 20725273, 20725298)
# Titles that say more than the word, or whose word the avatar uses for another sign.
RENAMED = {
    "10": "DEZ", "100": "CEM", "1 milhão": "UM_MILHÃO", "1 bilhão": "UM_BILHÃO", "1º (primeiro)": "PRIMEIRO",
    "2º (segundo)": "SEGUNDO_LUGAR", "3º (terceiro)": "TERCEIRO", "4º (quarto)": "QUARTO_LUGAR",
    "5º (quinto)": "QUINTO", "Acalmar - Descansar": "ACALMAR", "Afastado": "LONGE", "Longe (um do outro)": "LONGE",
    "Com licença - Por favor": "POR_FAVOR", "Conhecido": "CONHECIDO", "Embaixo - abaixo": "ABAIXO", "Em breve": "BREVE",
    "Em cima": "CIMA", "Esposo": "MARIDO", "Hoje - Agora": "HOJE", "Seu - Sua": "SEU", "Solteiro(a)": "SOLTEIRO",
}


def label(title: str) -> str:
    """The avatar's name of the sign when it has one, otherwise the title itself in the same style."""
    if title in RENAMED:
        name = RENAMED[title]
        return avatar_signs().get(name, name)
    words = title.rstrip("!").upper()
    name = words.replace(" ", "_")
    name = avatar_words().get(words, name) if name not in avatar_signs() else name
    return avatar_signs().get(name, name)


def write(corpus: Path, clips: Iterable[tuple[np.ndarray, str, str]]) -> None:
    frames, sentences, signers = zip(*[clip for clip in clips if len(clip[0]) >= 8])
    np.savez_compressed(
        corpus, frames=np.concatenate(frames).astype(np.float32), ends=np.cumsum([len(f) for f in frames]),
        sentences=np.array(sentences), signers=np.array(signers),
    )
    print(f"{len(frames)} recordings, {len(set(sentences))} signs")


def _read(video: Path, model: Path) -> tuple[np.ndarray, str, str]:
    frames, times = extract_video(video, model)
    return resample_to_fps(frames, times), label(video.stem), f"SYNAE {video.parent.name}"


def synae(videos: Path, model: Path, corpus: Path, workers: int) -> None:
    files = sorted(f for f in videos.rglob("*.mp4") if len(f.stem) > 1)  # single letters are the manual alphabet
    with ProcessPoolExecutor(workers) as pool:
        write(corpus, pool.map(partial(_read, model=model), files))


class PlainPickle(pickle.Unpickler):
    """A downloaded pickle may hold only numbers, text, lists and dictionaries."""

    def find_class(self, module: str, name: str):
        raise pickle.UnpicklingError(f"Refused {module}.{name}.")


def signedu_clip(video: dict) -> np.ndarray:
    """Image coordinates to the 162-value layout: shoulder width 1, origin between the shoulders, Y up."""
    frames, times = [], []
    for index, seen in enumerate(video["quadros"]):
        if not seen or not seen.get("corpo"):
            continue
        ratio = seen.get("proporcao") or 4 / 3
        body = np.array([point[:2] for point in seen["corpo"]], float) * (ratio, -1)
        origin, span = (body[1] + body[2]) / 2, np.linalg.norm(body[1] - body[2])
        if span < 0.05:
            continue
        frame = np.zeros((54, 3))
        frame[:6, :2] = (body[1:7] - origin) / span
        if seen.get("pontos"):
            hand = np.array([[p["x"] * ratio, -p["y"], -p["z"] * ratio] for p in seen["pontos"]])
            hand[:, :2] -= origin
            frame[33:] = hand / span
        frames.append(frame)
        times.append(1000 * index / video["quadros_por_segundo"])
    if len(frames) < 8:
        return np.empty((0, 162), np.float32)
    points = np.stack(frames)
    # The set does not say which hand it is: it belongs to the closest wrist.
    seen = points[:, 33:].any(axis=(1, 2))
    left, right = (np.median(np.linalg.norm(points[seen, 33, :2] - points[seen, wrist, :2], axis=1)) for wrist in (4, 5))
    if left < right:
        points[:, 12:33], points[:, 33:] = points[:, 33:].copy(), 0
    clip = resample_to_fps(points.reshape(len(points), -1).astype(np.float32), np.array(times))
    return mirror(clip) if left < right else clip


def signedu(detections: Path, corpus: Path) -> None:
    with detections.open("rb") as stream:
        videos = PlainPickle(stream).load()
    write(corpus, ((signedu_clip(video), label(word), "SIGNEDU 01")
                   for (word, _), video in videos.items() if len(word) > 1))


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    commands = parser.add_subparsers(dest="command", required=True)
    command = commands.add_parser("synae")
    command.add_argument("videos", type=Path)
    command.add_argument("model", type=Path)
    command.add_argument("corpus", type=Path)
    command.add_argument("--workers", type=int, default=4)
    command = commands.add_parser("signedu")
    command.add_argument("detections", type=Path)
    command.add_argument("corpus", type=Path)
    args = parser.parse_args()
    if args.command == "synae":
        synae(args.videos, args.model, args.corpus, args.workers)
    else:
        signedu(args.detections, args.corpus)


if __name__ == "__main__":
    main()
