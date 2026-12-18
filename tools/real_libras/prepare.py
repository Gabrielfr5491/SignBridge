"""Fetch only pinned research inputs. Verify local copies before extraction."""

from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
import subprocess
import hashlib
import json
import re


def download(record):
    name, url, sha = record
    path = Path("data") / name
    path.parent.mkdir(parents=True, exist_ok=True)
    if not path.exists():
        tmp = path.with_suffix(path.suffix + ".part")
        subprocess.run(
            ["curl", "-fsSL", "--max-time", "120", "--retry", "2", url, "-o", str(tmp)],
            check=True,
        )
        if hashlib.sha256(tmp.read_bytes()).hexdigest() != sha:
            raise ValueError(name)
        tmp.replace(path)
    if hashlib.sha256(path.read_bytes()).hexdigest() != sha:
        raise ValueError(name)


if __name__ == "__main__":
    root = "https://huggingface.co/datasets/gfmanica/deep-libras/resolve/8ac7a1928db04cf52105f6eed411724cc97d7540/"
    records = [
        (
            "face.zip",
            "https://archive.ics.uci.edu/static/public/317/grammatical+facial+expressions.zip",
            "ce27508a5f86ebcfc84aa44d40a62c163aeaf4a70ab9f85463f4e840b74344bf",
        ),
        (
            "holistic.task",
            "https://storage.googleapis.com/mediapipe-models/holistic_landmarker/holistic_landmarker/float16/1/holistic_landmarker.task",
            "e2dab61191e2dcd0a15f943d8e3ed1dce13c82dfa597b9dd39f562975a50c3f8",
        ),
    ]
    hashes = json.loads(Path("videos.sha256.json").read_text())
    if len(hashes) != 320 or len(set(hashes.values())) != 320:
        raise ValueError("Invalid source set")
    for name, sha in hashes.items():
        if not re.fullmatch(r"[a-zA-Z0-9-]+\.mp4", name):
            raise ValueError(name)
        records.append(("videos/" + name, root + name, sha))
    with ThreadPoolExecutor(4) as pool:
        list(pool.map(download, records))
