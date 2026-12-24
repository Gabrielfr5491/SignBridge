"""Turn the videos of the Libras Signbank into a corpus for train_sign_matcher.py.

    python extract_signbank.py holistic_landmarker.task signbank.npz --workers 4

Libras Signbank (UFSC): Quadros, R. Libras Signbank. Versão 2.0. 2023. https://signbank.libras.ufsc.br, CC BY-NC-SA 4.0.
About 3,000 signs, one video of each by a deaf signer. This reads the copy in huggingface.co/datasets/MALTA-Lab/MALTA_LIBRAS
(only the folder ufsc_v2), 32 pictures per sign, one file at a time and keeps only the coordinates, which stay out of Git
(tools/data/ is ignored). A recording keeps the name of its file; sign_clips.py gives it the name of the list.
"""

from __future__ import annotations

import argparse
import io
import json
import re
import unicodedata
import urllib.parse
import urllib.request
from concurrent.futures import ProcessPoolExecutor
from functools import partial
from pathlib import Path
from typing import Iterable

import numpy as np
import torch

from libras_vocabulary import avatar_signs, avatar_words, names_of_signs, one_name

REPOSITORY = "https://huggingface.co/{}datasets/MALTA-Lab/MALTA_LIBRAS/{}"
FOLDER = "malta_libras_complete/ufsc_v2"  # the other folders have no licence of their own
SIDE = 720  # the pictures are 16:9 squeezed into a square; the signer is in the middle
FEWEST = 16  # pictures with a visible body
# Words whose video shows another sense than the avatar's sign of that name: "quarto" is the bedroom, not the fourth.
SENSES = {
    "ABAIXAR": "ABAIXAR&OBJETO", "BALANÇAR": "BALANÇAR&BALANÇO", "COLAR": "GRUDAR", "COMPANHIA": "ACOMPANHAR",
    "ESPÍRITO_SANTO": "ESPÍRITO_SANTO&ESTADO", "FECHAR": "FECHAR&PORTA", "MONITOR": "MONITOR&ASSISTENTE",
    "NATAL": "NATAL&CIDADE", "PROVAR": "COMPROVAR", "QUARTO": "QUARTO&CÔMODO", "RELACIONAR": "RELACIONAR&COMPARAR",
    "SACAR": "SACAR&DINHEIRO", "SEGURANÇA": "SEGURA", "SEMINÁRIO": "SEMINÁRIO&RELIGIÃO",
}


def sign_name(file: str) -> str:
    """The name in the list of the sign in a file: "CASA2" is another way of signing CASA.

    A word with a text of its own is a sign of its own. Otherwise it is the avatar's sign for the word, if there is one.
    """
    name = re.sub(r"\d+$", "", unicodedata.normalize("NFC", file)).replace("-", "_").replace(" ", "_").strip("_").upper()
    if name in SENSES:
        return SENSES[name]
    if one_name(name) in names_of_signs():
        return name
    signs, words = avatar_signs(), avatar_words()
    word = words.get(name) or words.get(name.replace("_", " "))
    return signs.get(name) or (signs.get(word, word) if word else name)


def files() -> Iterable[str]:
    url = REPOSITORY.format("api/", f"tree/main/{FOLDER}?recursive=true&limit=1000")
    while url:
        with urllib.request.urlopen(url, timeout=60) as answer:
            yield from (row["path"] for row in json.load(answer) if row["path"].endswith(".pt"))
            following = re.search(r'<([^>]+)>; rel="next"', answer.headers.get("Link", ""))
        url = following.group(1) if following else None


def read(path: str, model: Path) -> tuple[np.ndarray, str] | None:
    import cv2
    import mediapipe as mp

    from dataset_miner import convert_mediapipe_to_gltf, normalize_anatomical_frame
    from extract_uece_landmarks import _points

    with urllib.request.urlopen(REPOSITORY.format("", f"resolve/main/{urllib.parse.quote(path)}"), timeout=90) as answer:
        pictures = torch.load(io.BytesIO(answer.read()), map_location="cpu", weights_only=True)
    vision, frames = mp.tasks.vision, []
    options = vision.HolisticLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(model_asset_path=str(model)), running_mode=vision.RunningMode.VIDEO)
    with vision.HolisticLandmarker.create_from_options(options) as tracker:
        for number, picture in enumerate(pictures.permute(0, 2, 3, 1).numpy()):
            wide = cv2.resize(picture, (SIDE * 16 // 9, SIDE), interpolation=cv2.INTER_CUBIC)
            middle = (wide.shape[1] - SIDE) // 2
            image = mp.Image(image_format=mp.ImageFormat.SRGB, data=wide[:, middle : middle + SIDE].copy())
            found = tracker.detect_for_video(image, number * 100)
            if len(found.pose_world_landmarks) < 23:
                continue
            body = convert_mediapipe_to_gltf(_points(found.pose_world_landmarks))
            if not np.linalg.norm(body[11] - body[12]) >= 0.05:
                continue
            hands = [convert_mediapipe_to_gltf(_points(hand)) if len(hand) == 21 else None
                     for hand in (found.left_hand_world_landmarks, found.right_hand_world_landmarks)]
            frames.append(normalize_anatomical_frame(body, *hands))
    if len(frames) < FEWEST:
        return None
    return np.array(frames, np.float32).reshape(-1, 162), Path(path).stem


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("model", type=Path)
    parser.add_argument("corpus", type=Path)
    parser.add_argument("--workers", type=int, default=2)
    parser.add_argument("--limit", type=int, help="only the first files, to try it")
    args = parser.parse_args()
    paths = sorted(files())[: args.limit]
    with ProcessPoolExecutor(args.workers) as pool:
        clips = [clip for clip in pool.map(partial(read, model=args.model), paths) if clip is not None]
    frames, names = zip(*clips)
    np.savez_compressed(args.corpus, frames=np.concatenate(frames), ends=np.cumsum([len(f) for f in frames]),
                        sentences=np.array(names), signers=np.array(["SIGNBANK 1"] * len(names)))
    print(f"{len(names)} recordings, {len({sign_name(name) for name in names})} signs")


if __name__ == "__main__":
    main()
