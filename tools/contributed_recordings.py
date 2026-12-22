"""Turn the recordings made on the site (/gravar) into a corpus for train_libras_sequence.py --extra.

    python contributed_recordings.py gravacoes-signbridge.json data/contributed/contributed.npz

The file comes from the "Baixar para o treino" button of /gravar/revisar and only has approved takes. Download it
again before every training: whoever deleted their recordings on the site is then left out. It has movement
coordinates of real people, so keep it out of Git (tools/data/ is ignored) and delete it after training.
The byte layout is described in frontend/src/app/recording/motion.ts.
"""

from __future__ import annotations

import argparse
import base64
import json
from collections import defaultdict
from pathlib import Path

import numpy as np

from dataset_miner import MIN_SHOULDER_SPAN_METERS, convert_mediapipe_to_gltf, normalize_anatomical_frame
from libras_sequence import resample_to_fps

POSE_POINTS, HAND_POINTS, FACE_VALUES = 25, 21, 52
UNITS_PER_METER = 10_000
FRAME = np.dtype([
    ("time", "<u2"),
    ("pose", "<i2", (POSE_POINTS, 3)),
    ("left", "<i2", (HAND_POINTS, 3)),
    ("right", "<i2", (HAND_POINTS, 3)),
    ("face", "u1", (FACE_VALUES,)),
])


def decode(data: str) -> np.ndarray:
    raw = base64.b64decode(data, validate=True)
    if not raw or len(raw) % FRAME.itemsize:
        raise ValueError(f"Expected {FRAME.itemsize} bytes per frame, got {len(raw)} bytes.")
    return np.frombuffer(raw, FRAME)


def model_frames(take: np.ndarray) -> np.ndarray:
    """The (T, 162) frames that extract_uece_landmarks.py would give for the same movement."""
    frames, times = [], []
    for row in take:
        pose, left, right = (
            convert_mediapipe_to_gltf(row[part].astype(np.float32) / UNITS_PER_METER)
            for part in ("pose", "left", "right")
        )
        if not np.linalg.norm(pose[11] - pose[12]) >= MIN_SHOULDER_SPAN_METERS:
            continue
        frames.append(normalize_anatomical_frame(pose, left, right))
        times.append(int(row["time"]))
    if len(frames) < 8:
        raise ValueError("Fewer than 8 frames with a visible body.")
    return resample_to_fps(np.asarray(frames), np.asarray(times))


def pack(export: Path, corpus: Path) -> None:
    content = json.loads(export.read_text(encoding="utf-8"))
    if content.get("format") != "signbridge-recordings" or content.get("version") != 1:
        raise ValueError("This file was not downloaded from /gravar/revisar.")
    clips, sentences, signers, hands = [], [], [], []
    people: dict[str, set[str]] = defaultdict(set)
    for take in content["takes"]:
        try:
            if take["layout"] != 1:
                raise ValueError(f"unknown layout {take['layout']}")
            clip = model_frames(decode(take["data"]))
        except ValueError as error:
            print(f"{take['id']}: {error}")
            continue
        clips.append(clip)
        # A sign keeps its name in models/avatar-signs/signs.json; anything else is a Portuguese sentence.
        sentences.append(take.get("sign") or take["text"].rstrip(". "))
        signers.append(f"SITE {take['signer']}")
        hands.append(take["hand"])
        people[sentences[-1]].add(take["signer"])
    if not clips:
        raise ValueError("No usable recording in this file.")
    corpus.parent.mkdir(parents=True, exist_ok=True)
    np.savez_compressed(
        corpus, frames=np.concatenate(clips), ends=np.cumsum([len(c) for c in clips]),
        sentences=np.array(sentences), signers=np.array(signers),
        # A left-handed person signs the mirror image, which the current model does not recognize.
        hands=np.array(hands),
    )
    print(f"{len(clips)} recordings, {len(people)} sentences, {len(set(signers))} people")
    for sentence, who in sorted(people.items(), key=lambda item: len(item[1])):
        if len(who) < 5:
            print(f"  only {len(who)} people: {sentence}")


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("export", type=Path)
    parser.add_argument("corpus", type=Path)
    args = parser.parse_args()
    pack(args.export, args.corpus)


if __name__ == "__main__":
    main()
