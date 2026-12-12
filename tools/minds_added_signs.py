"""Download explicitly annotated MINDS concepts for local research models."""
from __future__ import annotations

import argparse
import json
import urllib.request
from concurrent.futures import ThreadPoolExecutor
from functools import partial
from pathlib import Path

from minds_rgb_subset import RECORD, download_signer

# These are corpus labels, not aliases of existing SignBridge production concepts.
ADDED_CONCEPTS = {"amarelo": "COLOR_YELLOW", "espelho": "NOUN_MIRROR"}


EXPANSION_CONCEPTS = {
    "acontecer": "VERB_HAPPEN",
    "esquina": "NOUN_CORNER",
    "filho": "NOUN_SON",
    "sapo": "NOUN_FROG",
}
COHORTS = {"12": ADDED_CONCEPTS, "16": EXPANSION_CONCEPTS}


def download(output: Path, workers: int = 3, cohort: str = "12") -> None:
    with urllib.request.urlopen(RECORD, timeout=30) as response:
        metadata = json.load(response)
    if metadata["metadata"].get("license", {}).get("id") != "cc-by-4.0":
        raise ValueError("MINDS-Libras record does not report the expected license")
    files = {item["key"]: item for item in metadata["files"]}
    retrieve = partial(download_signer, files=files, output=output, per_concept=1, concepts=COHORTS[cohort])
    with ThreadPoolExecutor(max_workers=workers) as pool:
        list(pool.map(retrieve, (10, 11, 12, 8, 9, 1, 2, 3, 4, 5, 6, 7)))


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--output", required=True, type=Path)
    parser.add_argument("--workers", type=int, choices=range(1, 5), default=3)
    parser.add_argument("--cohort", choices=COHORTS, default="12")
    args = parser.parse_args()
    download(args.output, args.workers, args.cohort)
