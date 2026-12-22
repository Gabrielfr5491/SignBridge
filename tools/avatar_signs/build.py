"""Gera models/avatar-signs a partir do dicionário de sinais do VLibras.

    pip install numpy wordfreq simplemma
    python tools/avatar_signs/build.py --avatar frontend/public/assets/avatars/brunette-t.glb

Baixa os sinais escolhidos (~250 MB na primeira vez, guardados em --cache), adapta cada um ao avatar
e grava signs.bin, signs.json e words.tsv. O formato está descrito em docs/avatar-signs.md.
"""

from __future__ import annotations

import argparse
import hashlib
import json
import multiprocessing
import re
import struct
import urllib.parse
import urllib.request
import zlib
from concurrent.futures import ThreadPoolExecutor
from pathlib import Path

import numpy as np

import lexicon
from retarget import FINGERS, Retargeter, sign_window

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
    out = [struct.pack("<HBHHB", frames, FPS, round(window[0] * 1000), round(window[1] * 1000), len(BONES))]
    for bone in BONES:
        q = local[bone].copy()
        flips = np.cumprod(np.where(np.sum(q[1:] * q[:-1], -1) < 0, -1, 1))
        q[1:] *= flips[:, None]
        still = np.abs(q - q[0]).max() < 1.5e-3
        values = np.round((q[:1] if still else q) * QUANT).astype(np.int32)
        steps = np.diff(values, axis=0, prepend=np.zeros((1, 4), np.int32)).astype("<i2")
        out.append(struct.pack("<B", int(still)) + steps.T.tobytes())
    out.append(struct.pack("<B", len(face)))
    for name, values in face.items():
        out.append(struct.pack("<B", FACE.index(name)) + np.round(values * 255).astype(np.uint8).tobytes())
    return zlib.compress(b"".join(out), 9)


_worker: Retargeter


def _start(source, target):
    global _worker
    _worker = Retargeter(source, target)


def _convert(job):
    name, path, held = job
    times, local, face = _worker(json.loads(Path(path).read_text()), FPS)
    window = sign_window(_worker, times, local, held)
    # Um mesmo avatar não troca de mão dominante entre um sinal e outro. Ficam como estão os sinais em
    # que o lado faz parte do sentido.
    if not SIDE_MATTERS.search(name) and _worker.leads_with_left(times, local, window):
        local, face = _worker.mirror(local, face)
    if not all(np.isfinite(q).all() for q in local.values()):
        raise ValueError(f"{name}: rotação inválida")
    return name, encode(times, local, face, window)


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
        index = build_signs(args, manifest, sorted(signs))

    words = {**phrases, **lexicon.prefer_infinitives(forms, index)}
    (args.out / "words.tsv").write_text("".join(f"{k}\t{v}\n" for k, v in sorted(words.items())))
    print(f"{len(index)} sinais, {len({tuple(v) for v in index.values()})} movimentos, {len(words)} palavras")


def build_signs(args, manifest: dict, names: list[str]) -> dict[str, tuple[int, int]]:
    source = fetch(args.cache, "avatar.glb")
    with ThreadPoolExecutor(24) as pool:
        paths = list(pool.map(lambda n: fetch(args.cache, manifest[n]["file"]), names))
    jobs = [(n, str(p), manifest[n].get("held")) for n, p in zip(names, paths)]
    with multiprocessing.Pool(initializer=_start, initargs=(source, args.avatar)) as pool:
        encoded = dict(pool.imap_unordered(_convert, jobs, chunksize=16))

    # Muitas palavras do dicionário repetem o mesmo movimento: cada um entra uma vez no arquivo.
    seen: dict[str, tuple[int, int]] = {}
    index, blob = {}, bytearray()
    for name in names:
        data = encoded[name]
        key = hashlib.sha256(data).hexdigest()
        if key not in seen:
            seen[key] = (len(blob), len(data))
            blob += data
        index[name] = seen[key]

    (args.out / "signs.bin").write_bytes(blob)
    header = {
        "format": 1, "quant": QUANT, "bones": BONES, "face": FACE, "concepts": lexicon.CONCEPTS,
        "directions": lexicon.DIRECTIONS, "signs": index,
    }  # fmt: skip
    (args.out / "signs.json").write_text(json.dumps(header, ensure_ascii=False, separators=(",", ":")) + "\n")
    return index


if __name__ == "__main__":
    main()
