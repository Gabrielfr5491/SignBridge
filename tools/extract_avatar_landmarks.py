"""Turn the free VLibras avatar clips (PM-Monte/libras-livre-sinais, GPL-3.0) into 162-value landmark frames.

    python extract_avatar_landmarks.py clips_dir avatar.glb signs.npz

Forward kinematics on the avatar skeleton gives the joints MediaPipe reports for a person: shoulders, elbows,
wrists and 21 points per hand. Clips and results stay out of Git (tools/data/ is ignored).
"""

from __future__ import annotations

import argparse
import json
import re
import struct
from concurrent.futures import ProcessPoolExecutor
from functools import lru_cache
from pathlib import Path

import numpy as np

from dataset_miner import normalize_anatomical_frame
from libras_sequence import FPS

# Base bone of thumb, index, middle, ring and little finger, then the bones that follow it.
FINGERS = (("004", "014", "013"), ("003", "012", "011"), ("002", "010", "009"), ("001", "008", "007"), ("", "006", "005"))
TIP_LENGTH = 0.85  # fingertip beyond the last joint, relative to the previous segment


def finger_bones(side: str) -> list[list[str]]:
    return [[f"BnDedo1{side}{number}" for number in finger] for finger in FINGERS]


def track_key(name: str) -> str:
    return re.sub(r"[.\s]", "", name)


def read_skeleton(glb: Path) -> tuple[list[str], list[int], np.ndarray, np.ndarray]:
    """Bone names, parents and rest pose, parents always before children."""
    data = glb.read_bytes()
    length = struct.unpack("<I", data[12:16])[0]
    nodes = json.loads(data[20 : 20 + length])["nodes"]
    parent = {child: i for i, node in enumerate(nodes) for child in node.get("children", [])}

    def depth(i: int) -> int:
        return 0 if i not in parent else 1 + depth(parent[i])

    order = sorted(range(len(nodes)), key=depth)
    place = {node: i for i, node in enumerate(order)}
    names = [track_key(nodes[i].get("name", str(i))) for i in order]
    parents = [place[parent[i]] if i in parent else -1 for i in order]
    offsets = np.array([nodes[i].get("translation", (0, 0, 0)) for i in order], float)
    turns = np.array([nodes[i].get("rotation", (0, 0, 0, 1)) for i in order], float)
    return names, parents, offsets, turns


def rotate(q: np.ndarray, v: np.ndarray) -> np.ndarray:
    t = 2 * np.cross(q[..., :3], v)
    return v + q[..., 3:] * t + np.cross(q[..., :3], t)


def multiply(a: np.ndarray, b: np.ndarray) -> np.ndarray:
    xyz = a[..., 3:] * b[..., :3] + b[..., 3:] * a[..., :3] + np.cross(a[..., :3], b[..., :3])
    w = a[..., 3:] * b[..., 3:] - (a[..., :3] * b[..., :3]).sum(-1, keepdims=True)
    return np.concatenate([xyz, w], -1)


def sample(track: dict, times: np.ndarray, quaternion: bool) -> np.ndarray:
    values = np.asarray(track["values"], float).reshape(len(track["times"]), -1)
    if quaternion:  # neighbouring keys on the same hemisphere, so that blending takes the short way
        flips = np.cumprod(np.r_[1.0, np.where((values[1:] * values[:-1]).sum(1) < 0, -1.0, 1.0)])
        values = values * flips[:, None]
    out = np.stack([np.interp(times, track["times"], column) for column in values.T], 1)
    return out / np.linalg.norm(out, axis=1, keepdims=True) if quaternion else out


def pose_joints(clip: dict, skeleton, fps: int = FPS) -> tuple[dict[str, np.ndarray], dict[str, np.ndarray]]:
    names, parents, offsets, turns = skeleton
    tracks = {track["name"]: track for track in clip["tracks"]}
    times = np.arange(0, clip["duration"] + 1e-6, 1 / fps)
    place, turn = [], []
    for i, name in enumerate(names):
        offset = np.broadcast_to(offsets[i], (len(times), 3))
        local = np.broadcast_to(turns[i], (len(times), 4))
        if f"{name}.position" in tracks:
            offset = sample(tracks[f"{name}.position"], times, False)
        if f"{name}.quaternion" in tracks:
            local = sample(tracks[f"{name}.quaternion"], times, True)
        p = parents[i]
        place.append(offset if p < 0 else place[p] + rotate(turn[p], offset))
        turn.append(local if p < 0 else multiply(turn[p], local))
    return dict(zip(names, place)), dict(zip(names, turn))


def clip_frames(clip: dict, skeleton) -> np.ndarray:
    joints, _ = pose_joints(clip, skeleton)
    count = len(joints["BnMaoL"])
    pose, hands = np.zeros((count, 33, 3)), {}
    for side, first in (("L", 0), ("R", 1)):
        points = [joints[f"BnMao{side}"]]
        for bones in finger_bones(side):
            chain = [joints[bone] for bone in bones]
            points += [*chain, chain[-1] + TIP_LENGTH * (chain[-1] - chain[-2])]
        hands[side] = np.stack(points, 1)
        for landmark, value in ((11, joints[f"BnBraco{side}"]), (13, joints[f"BnAntBraco{side}"]), (15, points[0]),
                                (17, points[17]), (19, points[5]), (21, points[4])):
            pose[:, landmark + first] = value
    return np.stack([normalize_anatomical_frame(pose[t], hands["L"][t], hands["R"][t]) for t in range(count)])


@lru_cache(maxsize=1)
def _skeleton(glb: str):
    return read_skeleton(Path(glb))


def convert(job: tuple[str, str]) -> tuple[str, np.ndarray] | None:
    path, glb = job
    try:
        clip = json.loads(Path(path).read_text(encoding="utf-8"))
        return Path(path).stem, clip_frames(clip, _skeleton(glb)).astype(np.float32)
    except (ValueError, KeyError, IndexError):
        return None


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("clips", type=Path)
    parser.add_argument("avatar", type=Path)
    parser.add_argument("out", type=Path)
    args = parser.parse_args()
    jobs = [(str(path), str(args.avatar)) for path in sorted(args.clips.glob("**/*.json"))]
    with ProcessPoolExecutor() as pool:
        done = [r for r in pool.map(convert, jobs, chunksize=64) if r and len(r[1]) >= 4 and np.isfinite(r[1]).all()]
    np.savez_compressed(args.out, frames=np.concatenate([f for _, f in done]),
                        ends=np.cumsum([len(f) for _, f in done]), names=np.array([n for n, _ in done]))
    print(json.dumps({"clips": len(jobs), "converted": len(done)}))


if __name__ == "__main__":
    main()
