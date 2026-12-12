"""Select Kinect RGB clips from the official MINDS-Libras archive using bounded byte ranges."""
from __future__ import annotations

import argparse
import io
import json
import re
import shutil
import sys
import time
import urllib.error
import urllib.request
import zipfile
from concurrent.futures import ThreadPoolExecutor
from functools import partial
from pathlib import Path, PurePosixPath

RECORD = "https://zenodo.org/api/records/4322984"
MAX_MEMBER_BYTES = 96 * 1024 * 1024
READ_AHEAD = 16 * 1024 * 1024
PILOT_CONCEPTS = {"banheiro": "NOUN_BATHROOM", "cinco": "NUM_FIVE", "vacina": "NOUN_VACCINE"}
MVP_OVERLAP = {
    **PILOT_CONCEPTS,
    "aluno": "NOUN_STUDENT",
    "barulho": "NOUN_NOISE",
    "conhecer": "VERB_KNOW",
    "maca": "NOUN_APPLE",
    "medo": "NOUN_FEAR",
    "ruim": "ADJ_BAD",
    "vontade": "NOUN_WILL",
}


class RangeReader(io.RawIOBase):
    """A seekable reader which refuses servers that ignore requested ranges."""

    def __init__(self, url: str, size: int):
        self.url, self.size, self.pos = url, size, 0
        self.cache_start, self.cache = 0, b""
        self.read_ahead = READ_AHEAD

    def seekable(self):
        return True

    def tell(self):
        return self.pos

    def seek(self, offset, whence=io.SEEK_SET):
        target = {io.SEEK_SET: 0, io.SEEK_CUR: self.pos, io.SEEK_END: self.size}[whence] + offset
        if target < 0:
            raise ValueError("Cannot seek before archive start")
        self.pos = target
        return self.pos

    def read(self, size=-1):
        length = self.size - self.pos if size < 0 else min(size, self.size - self.pos)
        if length <= 0:
            return b""
        if length > MAX_MEMBER_BYTES:
            raise ValueError("Refusing unbounded/oversized ZIP read")
        if not self.cache_start <= self.pos <= self.cache_start + len(self.cache) - length:
            end = min(self.size, self.pos + max(length, self.read_ahead)) - 1
            request = urllib.request.Request(self.url, headers={"Range": f"bytes={self.pos}-{end}"})
            for attempt in range(3):
                try:
                    with urllib.request.urlopen(request, timeout=40) as response:
                        expected = f"bytes {self.pos}-{end}/{self.size}"
                        if response.status != 206 or response.headers.get("Content-Range") != expected:
                            raise ValueError(f"Unexpected archive range response, wanted {expected}")
                        payload = response.read(end - self.pos + 2)
                    if len(payload) != end - self.pos + 1:
                        raise OSError("Incomplete archive range")
                    self.cache, self.cache_start = payload, self.pos
                    break
                except urllib.error.HTTPError as exc:
                    if exc.code not in {429, 500, 502, 503, 504} or attempt == 2:
                        raise
                    time.sleep(2 ** attempt)
                except (TimeoutError, OSError):
                    if attempt == 2:
                        raise
                    time.sleep(2 ** attempt)
        index = self.pos - self.cache_start
        self.pos += length
        return self.cache[index:index + length]


def select_rgb_members(archive: zipfile.ZipFile, signer: int, gloss: str) -> list[zipfile.ZipInfo]:
    pattern = re.compile(
        rf"Sinalizador{signer:02d}/\d+{re.escape(gloss)}/0?{signer}-\d+{re.escape(gloss)}_[1-5]RGB\.mp4",
        re.IGNORECASE,
    )
    matches = sorted(
        (member for member in archive.infolist() if pattern.fullmatch(member.filename)),
        key=lambda member: member.filename,
    )
    if len(matches) != 5 or {m.filename[-8] for m in matches} != set("12345"):
        raise ValueError(f"Expected five numbered {gloss} source clips; found {len(matches)}")
    return matches


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", type=Path)
    parser.add_argument("--signers", type=int, nargs="+", default=[1, 2, 3, 4, 5, 6, 7])
    parser.add_argument("--per-concept", type=int, default=1)
    parser.add_argument("--concept-set", choices=("pilot", "mvp-overlap"), default="pilot")
    parser.add_argument("--jobs", type=int, choices=range(1, 5), default=1)
    args = parser.parse_args()
    if args.per_concept not in range(1, 6) or any(s not in range(1, 13) for s in args.signers):
        parser.error("Expected 1–5 samples and signer IDs in 1–12")
    with urllib.request.urlopen(RECORD, timeout=30) as response:
        metadata = json.load(response)
    if metadata["metadata"].get("license", {}).get("id") != "cc-by-4.0":
        raise ValueError("MINDS-Libras record no longer reports the expected license")
    files = {item["key"]: item for item in metadata["files"]}
    concepts = PILOT_CONCEPTS if args.concept_set == "pilot" else MVP_OVERLAP
    signers = list(dict.fromkeys(args.signers))
    work = partial(
        download_signer, files=files, output=args.output,
        per_concept=args.per_concept, concepts=concepts,
    )
    if args.jobs == 1:
        for signer in signers:
            work(signer)
    else:
        with ThreadPoolExecutor(max_workers=args.jobs) as pool:
            list(pool.map(work, signers))


def download_signer(signer, *, files, output, per_concept, concepts, repetitions=None):
    item = files[f"Sinalizador{signer:02d}.zip"]
    with RangeReader(item["links"]["self"], item["size"]) as reader, zipfile.ZipFile(reader) as archive:
        if output is None:
            for member in archive.infolist():
                if PurePosixPath(member.filename).suffix.lower() == ".mp4":
                    print(member.filename, member.file_size)
            return
        for name, concept in concepts.items():
            matches = select_rgb_members(archive, signer, name)
            numbers = tuple(range(1, per_concept + 1)) if repetitions is None else repetitions
            if not numbers or len(set(numbers)) != len(numbers) or any(n not in range(1, 6) for n in numbers):
                raise ValueError("Expected distinct recording numbers in 1–5")
            for number in numbers:
                member = matches[number - 1]
                if member.file_size > MAX_MEMBER_BYTES or member.compress_size > MAX_MEMBER_BYTES:
                    raise ValueError("Refusing unusually large RGB clip")
                target = output / f"minds-{signer:02d}" / concept / f"{number:02d}.mp4"
                if target.is_file() and target.stat().st_size == member.file_size:
                    continue
                target.parent.mkdir(parents=True, exist_ok=True)
                part = target.with_suffix(".part")
                try:
                    reader.read_ahead = min(MAX_MEMBER_BYTES, member.compress_size + 4_096)
                    with archive.open(member) as src, part.open("wb") as dst:
                        shutil.copyfileobj(src, dst, 256 * 1024)
                    part.replace(target)
                finally:
                    part.unlink(missing_ok=True)
                print(f"Downloaded {target.relative_to(output)}", file=sys.stderr, flush=True)


if __name__ == "__main__":
    main()
