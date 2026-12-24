"""Order in which /gravar asks people to record the avatar signs.

    pip install wordfreq
    python tools/avatar_signs/recording_list.py

tools/sign_priority.txt has sign names of models/avatar-signs/signs.json, one per line, that go first. After them come
the words of the front-desk sentences of the site, then the most frequent words in Portuguese. Names that share one
movement appear once, because one recording teaches all of them.
"""

from __future__ import annotations

import json
import re
from collections import Counter, defaultdict
from pathlib import Path

from wordfreq import zipf_frequency

ROOT = Path(__file__).resolve().parents[2]
PACK = ROOT / "models/avatar-signs"
PRIORITY = ROOT / "tools/sign_priority.txt"
FRONT = ROOT / "frontend/src/app"
OUTPUT = FRONT / "recording/sign-list.json"
SENTENCES = [FRONT / "atendimento/phrase-bank.ts", FRONT / "atendimento/live-topics.ts"]
MIGRATION = ROOT / "supabase/migrations/202612220001_recordings.sql"
VERBS = {"AJUDAR": "ajudo", "AVISAR": "aviso", "DAR": "dou para", "PERGUNTAR": "pergunto para"}
VERBS_TO_ME = {"AJUDAR": "me ajuda", "AVISAR": "me avisa", "DAR": "me dá", "PERGUNTAR": "me pergunta"}
PEOPLE = {"1S": "eu", "2S": "você", "3S": "ele", "1P": "nós", "2P": "vocês", "3P": "eles"}


def label(name: str) -> str:
    direction = re.fullmatch(r"([123][SP])_(\w+)_([123][SP])", name)
    if direction:
        person, verb, other = direction.groups()
        if (person, other) == ("1S", "2S") and verb in VERBS:
            return f"Eu {VERBS[verb]} você"
        if (person, other) == ("2S", "1S") and verb in VERBS_TO_ME:
            return f"Você {VERBS_TO_ME[verb]}"
        to = "mim" if other == "1S" else PEOPLE[other]
        return f"{verb.replace('_', ' ').capitalize()} ({PEOPLE[person]} para {to})"
    word, *context = name.replace("_", " ").split("&")
    if re.search(r"[AEIOUÁÂÃÉÊÍÓÔÕÚ]", word) and len(word) > 1:
        word = word.capitalize()
    return f"{word} ({', '.join(context).lower()})" if context else word


def frequency(name: str) -> float:
    words = name.split("&")[0].replace("_", " ").lower().split()
    return min(zipf_frequency(word, "pt") for word in words)


def main() -> None:
    signs = json.loads((PACK / "signs.json").read_text(encoding="utf-8"))["signs"]
    groups: dict[tuple[int, ...], list[str]] = defaultdict(list)
    for name, place in signs.items():
        groups[tuple(place)].append(name)
    group_of = {name: place for place, names in groups.items() for name in names}

    wanted = PRIORITY.read_text(encoding="utf-8").split()
    unknown = [name for name in wanted if name not in signs]
    if unknown:
        raise SystemExit(f"Not in signs.json: {', '.join(unknown)}")
    order = {place: rank for rank, place in reversed(list(enumerate(group_of[name] for name in wanted)))}

    words = dict(line.split("\t") for line in (PACK / "words.tsv").read_text(encoding="utf-8").splitlines())
    text = " ".join(path.read_text(encoding="utf-8") for path in SENTENCES)
    text = " ".join(re.findall(r"'([^']{8,})'", text + MIGRATION.read_text(encoding="utf-8")))
    service = Counter(group_of[words[w]] for w in re.findall(r"\w+", text.upper()) if words.get(w) in group_of)

    def key(place: tuple[int, ...]):
        names = groups[place]
        spelled = all(len(name) == 1 for name in names)  # Letters and numbers alone come last.
        return (order.get(place, len(order)), spelled, -service[place], -max(map(frequency, names)), names[0])

    chosen = []
    for place in sorted(groups, key=key):
        name = next((n for n in wanted if group_of[n] == place), None) or max(
            groups[place], key=lambda n: (len(n) > 1, frequency(n), n)
        )
        chosen.append([name, label(name)])
    lines = ",\n".join("  " + json.dumps(row, ensure_ascii=False) for row in chosen)
    OUTPUT.write_text(f"[\n{lines}\n]\n", encoding="utf-8")
    print(f"{len(chosen)} movements for {len(signs)} signs")


if __name__ == "__main__":
    main()
