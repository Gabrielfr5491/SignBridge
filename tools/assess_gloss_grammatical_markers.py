"""Corpus audit of explicit textual cue preservation, not a camera benchmark.
VLibrasBD v2, DOI 10.17632/ryj88ckjww.2, CC BY-SA 4.0.
Only aggregate counts are emitted; no sentence pair or corpus redistribution.
"""
import argparse
import collections
import csv
import hashlib
import json
import re
import unicodedata

LEXICAL_NO = re.compile(r"(?<!\w)não(?!\w)")
NEGATION_PT = re.compile(
    r"(?<!\w)(não|nem|nunca|jamais|nenhum(?:a|as|s)?|sem|tampouco|ninguém|nada)(?!\w)")


def normalize(value):
    return " ".join(unicodedata.normalize("NFC", value).casefold().split())


def heldout(value):
    return int.from_bytes(hashlib.sha256(normalize(value).encode()).digest()[:4], "big") % 100 >= 90


def audit(path):
    groups = collections.defaultdict(set)
    with open(path, encoding="utf-8-sig", newline="") as source:
        for row in csv.DictReader(source):
            gloss, pt = normalize(row["libras-gloss"]), normalize(row["pt-br"])
            if gloss and pt and heldout(gloss):
                groups[gloss].add(pt)
    counts = collections.Counter()
    for gloss, pts in groups.items():
        if len(pts) != 1:
            counts["ambiguous_heldout_groups_ignored"] += 1
            continue
        pt = next(iter(pts))
        counts["unambiguous_heldout_pairs"] += 1
        question = "[interrogação]" in gloss
        negative = bool(LEXICAL_NO.search(gloss))
        if question:
            counts["explicit_interrogation_gloss"] += 1
            counts["reference_has_question_mark"] += "?" in pt
            counts["synthetic_removed_question_detected"] += "?" not in pt.replace("?", "")
        if negative:
            counts["explicit_no_gloss"] += 1
            counts["reference_has_visible_negative_word"] += bool(NEGATION_PT.search(pt))
            counts["synthetic_removed_negative_detected"] += not NEGATION_PT.search(NEGATION_PT.sub("", pt))
        if question and negative:
            counts["both_markers"] += 1
            counts["reference_preserves_both"] += "?" in pt and bool(NEGATION_PT.search(pt))
    return {
        "dataset": "10.17632/ryj88ckjww.2",
        "license": "CC BY-SA 4.0",
        "counts": dict(counts),
        "limitations": "Explicit textual punctuation/negation often but not always maps to the selected PT lexical forms; checking a marker cannot establish semantic correctness. Synthetic removal controls are not model errors. No facial inference or continuous video.",
    }


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("csv")
    args = parser.parse_args()
    print(json.dumps(audit(args.csv), ensure_ascii=False, indent=2))
