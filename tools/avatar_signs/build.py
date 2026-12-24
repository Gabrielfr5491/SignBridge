"""Gera models/avatar-signs a partir do dicionário de sinais do VLibras.

    pip install numpy wordfreq simplemma
    python tools/avatar_signs/build.py --avatar frontend/public/assets/avatars/brunette-t.glb

Baixa os sinais escolhidos (~1 GB na primeira vez, guardados em --cache), adapta cada um ao avatar
e grava signs.bin, signs.json e words.tsv. O formato está descrito em docs/avatar-signs.md.

Os sinais são os das palavras frequentes (lexicon.py) e os que a tradução de frases usa (translation_signs.txt,
escrito por tools/libras_translation/avatar_signs.py).
"""

from __future__ import annotations

import argparse
import json
import multiprocessing
import re
import struct
import sys
import urllib.parse
import urllib.request
import zlib
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np

import lexicon
from retarget import FINGERS, Retargeter, sign_window

sys.path.append(str(Path(__file__).resolve().parents[1] / "libras_translation"))
from compare_clips import movements_in
from corpus import Movements

DATASET = "https://huggingface.co/datasets/PM-Monte/libras-livre-sinais/resolve/e4d6db7cb993c70c51722b943be5c868ee8d5600/"
FPS = 20
BONES = ["Spine", "Spine1", "Spine2", "Neck", "Head"] + [
    side + part
    for side in ("Left", "Right")
    for part in ["Shoulder", "Arm", "ForeArm", "Hand"] + [f"Hand{f}{k}" for f in FINGERS for k in (1, 2, 3)]
]
FACE = [
    "jawOpen", "cheekPuff", "mouthPucker", "mouthRollLower", "mouthRollUpper", "browInnerUp",
    "browOuterUpLeft", "browOuterUpRight", "browDownLeft", "browDownRight", "mouthSmileLeft",
    "mouthSmileRight", "mouthFrownLeft", "mouthFrownRight", "mouthUpperUpLeft", "mouthUpperUpRight",
    "eyeBlinkLeft", "eyeBlinkRight",
]  # fmt: skip
SIDE_MATTERS = re.compile(r"^.$|^[123]S_|_[123]S$|DIREIT|ESQUERD|LESTE|OESTE|ORIENT|OCIDENT|CORAÇÃO|MAPA")
QUANT = 4095  # cerca de 0,03 grau
FORMAT = 2
TRANSLATION_SIGNS = Path(__file__).with_name("translation_signs.txt")
IN_A_URL = re.compile(r"[\w&()+-]+")  # o site pede o clipe pelo nome; "R$" e "%" têm outros nomes


def fetch(cache: Path, relative: str) -> Path:
    path = cache / relative.replace("/", "__")
    if not path.exists():
        for attempt in range(4):
            try:
                with urllib.request.urlopen(DATASET + urllib.parse.quote(relative), timeout=60) as r:
                    data = r.read()
                break
            except OSError:
                if attempt == 3:
                    raise
        partial = path.with_suffix(".part")
        partial.write_bytes(data)
        partial.rename(path)
    return path


def encode(times, local, face, window) -> bytes:
    frames = len(times)
    still, values = [], []
    for bone in BONES:
        q = local[bone].copy()
        flips = np.cumprod(np.where(np.sum(q[1:] * q[:-1], -1) < 0, -1, 1))
        q[1:] *= flips[:, None]
        still.append(bool(np.abs(q - q[0]).max() < 1.5e-3))
        values.append(_bends(np.round((q[:1] if still[-1] else q) * QUANT).astype(np.int32)).T.ravel())
    values = np.concatenate(values)
    values = (values << 1) ^ (values >> 31)  # números pequenos, negativos ou não, ficam com o byte alto zerado
    out = [
        struct.pack("<HBHHB", frames, FPS, round(window[0] * 1000), round(window[1] * 1000), len(BONES)),
        bytes(still), (values & 255).astype(np.uint8).tobytes(), (values >> 8).astype(np.uint8).tobytes(),
        struct.pack("<B", len(face)),
    ]  # fmt: skip
    for name, weights in face.items():
        out.append(struct.pack("<B", FACE.index(name)) + np.round(weights * 255).astype(np.uint8).tobytes())
    return zlib.compress(b"".join(out), 9)


def _bends(values: np.ndarray) -> np.ndarray:
    """O primeiro valor, o primeiro passo e, daí em diante, quanto cada passo muda em relação ao anterior."""
    steps = np.diff(values, axis=0, prepend=np.zeros((1, 4), np.int32))
    bends = steps.copy()
    bends[2:] -= steps[1:-1]
    return bends


_worker: Retargeter


def _start(source, target):
    global _worker
    _worker = Retargeter(source, target)


def _convert(job):
    name, path, held, side_matters = job
    times, local, face = _worker(json.loads(Path(path).read_text()), FPS)
    window = sign_window(_worker, times, local, held)
    # Um mesmo avatar não troca de mão dominante entre um sinal e outro. Ficam como estão os sinais em
    # que o lado faz parte do sentido.
    if not side_matters and _worker.leads_with_left(times, local, window):
        local, face = _worker.mirror(local, face)
    if not all(np.isfinite(q).all() for q in local.values()):
        raise ValueError(f"{name}: rotação inválida")
    return name, encode(times, local, face, window)


def _same_movement(clips: list[tuple]) -> list[list[tuple]]:
    """Junta os nomes de um mesmo sinal: o mesmo movimento, no mesmo trecho e com a mesma mão."""
    groups: dict[str, list[tuple]] = {}
    for clip, movement in zip(clips, movements_in([Path(clip[1]) for clip in clips])):
        groups.setdefault(repr((movement, *clip[2:])), []).append(clip)
    return list(groups.values())


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    root = Path(__file__).resolve().parents[2]
    parser.add_argument("--avatar", type=Path, default=root / "frontend/public/assets/avatars/brunette-t.glb")
    parser.add_argument("--cache", type=Path, default=Path.home() / ".cache/signbridge-avatar-signs")
    parser.add_argument("--out", type=Path, default=root / "models/avatar-signs")
    parser.add_argument("--words-only", action="store_true", help="refaz só words.tsv, sem converter os sinais")
    args = parser.parse_args()
    args.cache.mkdir(parents=True, exist_ok=True)
    args.out.mkdir(parents=True, exist_ok=True)

    manifest = json.loads(fetch(args.cache, "manifest.json").read_text())["clips"]
    signs, forms, phrases = lexicon.build(manifest)
    if args.words_only:
        index = json.loads((args.out / "signs.json").read_text())["signs"]
        if missing := signs - index.keys():
            raise SystemExit(f"faltam sinais no pacote, rode sem --words-only: {sorted(missing)}")
    else:
        index = build_signs(args, manifest, sorted(signs) + TRANSLATION_SIGNS.read_text().split())

    words = {**phrases, **lexicon.prefer_infinitives(forms, index)}
    (args.out / "words.tsv").write_text("".join(f"{k}\t{v}\n" for k, v in sorted(words.items())))
    print(f"{len(index)} sinais, {len({tuple(v) for v in index.values()})} movimentos, {len(words)} palavras")


def packed(movements: list[tuple[list[str], bytes]]) -> tuple[dict[str, tuple[int, int]], bytes]:
    """Onde fica o movimento de cada nome. O dicionário guarda alguns movimentos em dois arquivos, como TER e TENHO, que só
    se mostram iguais depois de passados para o nosso avatar: cada um é gravado uma vez só."""
    index, blob, places = {}, bytearray(), {}
    for names, movement in movements:
        if movement not in places:
            places[movement] = (len(blob), len(movement))
            blob += movement
        index |= dict.fromkeys(names, places[movement])
    return index, bytes(blob)


def build_signs(args, manifest: dict, signs: list[str]) -> dict[str, tuple[int, int]]:
    """Converte uma vez cada movimento e o guarda com todos os nomes que o dicionário lhe dá."""
    movement_of = Movements.load(args.cache).of_name
    names: dict[int, dict[str, None]] = {}  # em ordem: primeiro o nome escolhido, depois os outros do mesmo movimento
    for name in signs:
        names.setdefault(movement_of[name], {name: None})
    for name, movement in movement_of.items():
        if movement in names and IN_A_URL.fullmatch(name):
            names[movement][name] = None

    source = fetch(args.cache, "avatar.glb")
    with ThreadPoolExecutor(24) as pool:
        wanted = [name for same in names.values() for name in same]
        path_of = dict(zip(wanted, pool.map(lambda name: str(fetch(args.cache, manifest[name]["file"])), wanted)))
    clips = [
        [(name, path_of[name], manifest[name].get("held"), SIDE_MATTERS.search(name) is not None) for name in same]
        for same in names.values()
    ]
    with multiprocessing.Pool(initializer=_start, initargs=(source, args.avatar)) as pool:
        groups = [group for found in pool.imap(_same_movement, clips, chunksize=16) for group in found]
        encoded = dict(pool.imap_unordered(_convert, [group[0] for group in groups], chunksize=16))

    index, blob = packed([([name for name, *_ in group if IN_A_URL.fullmatch(name)], encoded[group[0][0]]) for group in groups])
    (args.out / "signs.bin").write_bytes(blob)
    header = {
        "format": FORMAT, "quant": QUANT, "bones": BONES, "face": FACE, "concepts": lexicon.CONCEPTS,
        "directions": lexicon.DIRECTIONS, "signs": dict(sorted(index.items())),
    }  # fmt: skip
    (args.out / "signs.json").write_text(json.dumps(header, ensure_ascii=False, separators=(",", ":")) + "\n")
    return index


if __name__ == "__main__":
    main()
