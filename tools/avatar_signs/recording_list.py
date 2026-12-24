"""Order in which /gravar asks people to record the avatar signs.

    pip install wordfreq
    python tools/avatar_signs/recording_list.py

tools/sign_priority.txt has sign names of models/avatar-signs/signs.json, one per line, that go first. After them come
the words of the front-desk sentences of the site, then the most frequent words in Portuguese. Names that share one
movement appear once, because one recording teaches all of them: under the name that the recogniser uses for it, with the
text that the translator shows. Movements without a text, which the translator never offers, are left out.
"""

from __future__ import annotations

import json
import re
import sys
from collections import Counter, defaultdict
from pathlib import Path

from wordfreq import zipf_frequency

ROOT = Path(__file__).resolve().parents[2]
sys.path.append(str(ROOT / "tools"))
from libras_vocabulary import PRIORITY, avatar_signs, avatar_words, names_of_signs, one_name

FRONT = ROOT / "frontend/src/app"
OUTPUT = FRONT / "recording/sign-list.json"
SENTENCES = [FRONT / "atendimento/phrase-bank.ts", FRONT / "atendimento/live-topics.ts"]
MIGRATION = ROOT / "supabase/migrations/202612220001_recordings.sql"


def frequency(name: str) -> float:
    words = name.split("&")[0].replace("_", " ").lower().split()
    return min(zipf_frequency(word, "pt") for word in words)


def main() -> None:
    groups: dict[str, list[str]] = defaultdict(list)
    for name, movement in avatar_signs().items():
        groups[movement].append(name)
    wanted = PRIORITY.read_text(encoding="utf-8").split()
    if unknown := [name for name in wanted if name not in groups]:
        raise SystemExit(f"Not the name of a movement of signs.json: {', '.join(unknown)}")
    order = {name: rank for rank, name in enumerate(wanted)}

    signs, words = avatar_signs(), avatar_words()
    text = " ".join(path.read_text(encoding="utf-8") for path in SENTENCES)
    text = " ".join(re.findall(r"'([^']{8,})'", text + MIGRATION.read_text(encoding="utf-8")))
    service = Counter(signs[words[w]] for w in re.findall(r"\w+", text.upper()) if words.get(w) in signs)

    def key(movement: str):
        names = groups[movement]
        spelled = all(len(name) == 1 for name in names)  # Letters and numbers alone come last.
        return (order.get(movement, len(order)), spelled, -service[movement], -max(map(frequency, names)), names[0])

    texts = names_of_signs()
    rows = [(name, texts.get(one_name(name), ("", ""))[0]) for name in sorted(groups, key=key)]
    lines = ",\n".join("  " + json.dumps([name, text[0].upper() + text[1:]], ensure_ascii=False) for name, text in rows if text)
    OUTPUT.write_text(f"[\n{lines}\n]\n", encoding="utf-8")
    print(f"{sum(bool(text) for _, text in rows)} of {len(groups)} movements")


if __name__ == "__main__":
    main()
