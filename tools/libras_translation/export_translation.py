"""Writes what the site needs to say Portuguese sentences with signs: the network, in two ONNX files, and the candidates.

    python tools/libras_translation/export_translation.py --model model.pt --lexicon lexicon.pkl \
        --pack models/avatar-signs/signs.json --out models/avatar-translation --version 2026.12.1 \
        --examples tests/SignBridge.Tests/Fixtures/libras-translations.tsv

`reader.onnx` runs once per sentence and `picker.onnx` once per sign, for all the sentences of the beam at the same time.
`lexicon.bin.gz` has the candidates of every common word, already computed, with only the signs the avatar has.
`LibrasTranslator.cs` reads the three. `--examples` writes the translation next to each sentence of that file: the tests check
that the server gives the same ones.
"""

from __future__ import annotations

import argparse
import gzip
import json
import re
import struct
from collections.abc import Iterable, Sequence
from pathlib import Path

import numpy as np
import onnx
import torch
from candidates import FEATURES, LONGEST_PHRASE, SLOTS, Option, grade, normal
from dataset import RARE_SIGN
from musts import JOINING, denies
from onnxruntime.quantization import QuantType, quantize_dynamic
from picker import FARTHEST, Picker
from torch import nn
from torch.nn import functional as F
from translate import Translation, Translator
from senses import Run, Sense
from verbs import BOTH_WAYS, LACKING, NAME_SIGN, is_first_person, may_be_first_person, way_of
from word_forms import lemma

MAGIC, FORMAT = b"SBLT", 3
CHOICE = 3 + len(FEATURES)  # bytes of a sign of a word: its place, its verb and the features
EXPRESSION, SENSE = 4, 3  # bytes of a sign of an expression, and of the sense of a word
FIRST_PERSON = "eu "  # before "jogo", for the signs of the verb, without the ones of the noun
DROPPABLE = 1 << 15
OPSET = 17
FROM_READER = ("places", "signs_read", "keys", "prior", "empty", "needed", "words_read")


class Reader(nn.Module):
    """Everything that is computed once per sentence, without a batch."""

    def __init__(self, net: Picker):
        super().__init__()
        self.net = net

    def forward(self, words, letters, shapes, signs, features):
        mask = torch.ones_like(words, dtype=torch.bool)
        read = self.net.encode(words, letters, shapes, signs, features, mask)
        pairs = [_pairs(block.cross, read.words) for block in self.net.pickers]
        flat = read.signs.flatten(1, 2)
        return read.places, flat, read.keys, read.prior, read.empty, read.needed, torch.cat(pairs)


class Step(nn.Module):
    """One pick for every sentence of the beam. `past` keeps what the last picks left in each layer."""

    def __init__(self, net: Picker):
        super().__init__()
        self.net = net

    def forward(self, places, signs, keys, prior, empty, needed, words, picked, last, times, source, past):
        net = self.net
        slot = (picked - 1).clamp(min=0)
        x = places[0][slot // SLOTS] + net.widen_signs(signs[0][slot]) * 8
        x = torch.where((picked == 0)[:, None], net.start, x) + net.wave[past.shape[3]]
        x = x[:, None]
        past = past[:, source]
        present = []
        for i, block in enumerate(net.pickers):
            own = torch.cat([past[2 * i : 2 * i + 2], _pairs(block.own, block.own_norm(x))], 3)
            present.append(own)
            x = x + _attend(block.own, block.own_norm(x), own)
            x = x + _attend(block.cross, block.cross_norm(x), words[2 * i : 2 * i + 2])
            x = x + block.narrow(F.relu(block.wide(block.norm(x))))
        x = net.pick_norm(x)[:, 0]
        at = torch.arange(places.shape[1])
        apart = (at - last[:, None]).clamp(-FARTHEST, FARTHEST) + FARTHEST
        order = net.step[torch.where(at == 0, 2 * FARTHEST + 1, apart)] + net.again[times.clamp(max=2)]
        scores = net.query(x) @ keys[0].T / net.size**0.5 + prior
        scores = (scores + order[:, :, None].expand(-1, -1, SLOTS).flatten(1)).masked_fill(empty, -1e4)
        left = (needed * (times == 0)).sum(1)
        end = (x * net.end).sum(1) / net.size**0.5 * 4 - F.softplus(net.hold) * left
        return torch.cat([scores, end[:, None]], 1), torch.cat(present)


def _pairs(layer, x: torch.Tensor) -> torch.Tensor:
    """Keys and values [2, b, heads, n, d / heads]"""
    b, n, d = x.shape
    return layer.key_value(x).view(b, n, 2, layer.heads, d // layer.heads).permute(2, 0, 3, 1, 4)


def _attend(layer, x: torch.Tensor, pairs: torch.Tensor) -> torch.Tensor:
    """Attention of one position over the keys and values of the others, which can be the same for the whole batch."""
    b, n, d = x.shape
    query = layer.query(x).view(b, n, layer.heads, d // layer.heads).transpose(1, 2)
    share = (query @ pairs[0].transpose(-1, -2) / (d // layer.heads) ** 0.5).softmax(-1)
    return layer.out((share @ pairs[1]).transpose(1, 2).reshape(b, n, d))


def export_network(net: Picker, out: Path, settings: dict) -> None:
    n, b, size, heads = 7, 3, net.size, net.sizes["heads"]
    reader, step = Reader(net).eval(), Step(net).eval()
    signs = torch.randint(0, net.sizes["signs"], (1, n + 1, SLOTS))
    sentence = (
        torch.randint(0, net.sizes["words"], (1, n)), torch.randint(0, 99, (1, n, 16)), torch.randint(0, 6, (1, n)),
        signs, torch.rand(1, n + 1, SLOTS, len(FEATURES)),
    )  # fmt: skip
    with torch.no_grad():
        read = reader(*sentence)
    places = {1: "places"}
    slots = {1: "slots"}
    names = ["words", "letters", "shapes", "signs", "features"]
    axes = {name: {1: "words"} for name in names[:3]} | {name: places for name in names[3:]}
    of_read = {"places": places, "signs_read": slots, "keys": slots, "prior": slots, "empty": slots, "needed": places,
               "words_read": {3: "words"}}  # fmt: skip
    _export(reader, sentence, out / "reader.onnx", names, list(FROM_READER), axes | of_read, settings)
    layers = 2 * net.sizes["pickers"]
    picks = (
        torch.tensor([1, 0, 5]), torch.tensor([0, 0, 1]), torch.zeros(b, n + 1, dtype=torch.long), torch.tensor([0, 0, 1]),
        torch.rand(layers, b, heads, 2, size // heads),
    )  # fmt: skip
    beam = {0: "beam"}
    axes = of_read | {"picked": beam, "last": beam, "times": beam | places, "source": beam,
                      "past": {1: "before", 3: "picks"}, "scores": beam | {1: "answers"}, "present": {1: "beam", 3: "after"}}  # fmt: skip
    inputs = [*FROM_READER, "picked", "last", "times", "source", "past"]
    _export(step, (*read, *picks), out / "picker.onnx", inputs, ["scores", "present"], axes, settings)


def _export(module: nn.Module, example: tuple, path: Path, inputs, outputs, axes, settings: dict) -> None:
    whole = path.with_suffix(".whole.onnx")
    torch.onnx.export(module, example, str(whole), input_names=inputs, output_names=outputs, dynamic_axes=axes,
                      opset_version=OPSET, dynamo=False)  # fmt: skip
    quantize_dynamic(whole, path, weight_type=QuantType.QInt8, per_channel=True)
    whole.unlink()
    model = onnx.load(path)
    onnx.helper.set_model_props(model, {"signbridge": json.dumps(settings, ensure_ascii=False)})
    onnx.save(model, path)


def fnv1a64(text: str) -> int:
    value = 0xCBF29CE484222325
    for byte in text.encode():
        value = ((value ^ byte) * 0x100000001B3) & 0xFFFFFFFFFFFFFFFF
    return value


class Lexicon:
    """The candidates as bytes. Keys are 64-bit hashes in order, so that the site finds a word without loading any text.

    `names` are the signs of the avatar. Of the names that show the same movement, people read the one closest to the word
    they wrote, with verbs in the infinitive: "banheiro" is BANHEIRO, even if SANITÁRIO is the one used most, and "quero" is
    QUERER. Of an expression with no such name, they read the one in the lists: "dar de volta" is DEVOLVER, not RESTITUIR.
    """

    def __init__(self, translator: Translator, names: Iterable[str]):
        candidates = translator.candidates
        self.candidates, self.vocabulary, self.accents = candidates, translator.vocabulary, translator.accents
        self.droppable = translator.droppable
        self.names: dict[int, list[str]] = {}
        for name in sorted(names, key=lambda name: ("(" in name, "&" not in name, len(name), name)):
            self.names.setdefault(candidates.dictionary.movements.of_name[name], []).append(name)
        self.listed = {(" ".join(run), movement): name for run, of in candidates.expressions.items() for movement, name in of.items()}
        for run, known in candidates.senses.items():
            self.listed |= {(_said_by(run, sense), sense.movement): sense.name for sense in known}
        self.shown: dict[tuple[int, str], int] = {}  # places of the names, in the order they appear

    def place(self, movement: int, written: str = "") -> int:
        return self.shown.setdefault((movement, self.name(movement, written)), len(self.shown))

    def name(self, movement: int, written: str) -> str:
        names = self.names[movement]
        usual = self.candidates.dictionary.names[movement]
        closest = [name for form in _forms(written) for name in names if name.split("&")[0] == form]
        return next(name for name in (*closest, self.listed.get((written, movement)), usual, names[0]) if name in names)

    def write(self, words: Iterable[str]) -> bytes:
        tables, dictionary = self.candidates.tables, self.candidates.dictionary
        nothing = self._options("", self.candidates.of_nothing)
        of_word = {word: self._options(word, self.candidates.of_word(word)) for word in sorted(set(words))}
        verbs = {word: self.candidates.verb_of(word) for word in of_word if may_be_first_person(word)}
        of_word = {word: found for word, found in of_word.items() if found or word in self.vocabulary.words}
        for word, verb in verbs.items():
            if verb:
                of_word[FIRST_PERSON + word] = self._options(verb, self.candidates.of_first_person(word))
        exact: dict[str, list[tuple[int, float, int]]] = {}
        for run, movements in self.candidates.expressions.items():
            exact[" ".join(run)] = [(movement, 1.0, 0) for movement in movements]
        for run, options in tables.phrase.items():
            learned = [(movement, grade(chance), tables.apart.get((run, movement), 0)) for movement, chance, _ in options]
            exact.setdefault(" ".join(run), []).extend(learned)
        named = {" ".join(run): self._of_names(entries[:2]) for run, entries in dictionary.by_phrase.items()}
        senses = {" ".join(run): self._senses(run, known) for run, known in self.candidates.senses.items()}
        parts = [
            struct.pack("<I", len(nothing) // CHOICE) + nothing,
            self._keyed(of_word, [self._number(word) for word in of_word], CHOICE),
            self._keyed({run: self._chances(run, options) for run, options in exact.items()}, None, EXPRESSION),
            self._keyed(named, None, EXPRESSION),
            self._keyed(senses, None, SENSE),
            self._accents(),
        ]
        head = MAGIC + struct.pack("<IIII", FORMAT, SLOTS, len(FEATURES), LONGEST_PHRASE)
        return head + self._names() + b"".join(parts)

    def _number(self, word: str) -> bytes:
        """How the network numbers the word, with the highest bit set when a translation may drop it."""
        return struct.pack("<H", self.vocabulary.words.get(word, 0) | DROPPABLE * (word in self.droppable))

    def _options(self, word: str, options: Sequence[Option]) -> bytes:
        return b"".join(
            struct.pack("<HB", self.place(option.movement, word), option.verb & 0xFF)
            + bytes(np.round(np.array(option.features) * 255).astype(np.uint8))
            for option in options
        )

    def _chances(self, run: str, options: Sequence[tuple[int, float, int]]) -> bytes:
        """The signs of an expression, each one with the words that people also sign by themselves, as bits."""
        return b"".join(
            struct.pack("<HBB", self.place(movement, run), round(chance * 255), apart) for movement, chance, apart in options
        )

    def _senses(self, run: Run, known: Sequence[Sense]) -> bytes:
        """The sign of some words of the run, the first one of them (4 bits) and how many (4 bits)."""
        return b"".join(
            struct.pack("<HB", self.place(sense.movement, _said_by(run, sense)), sense.at << 4 | sense.size) for sense in known
        )

    def _of_names(self, entries: Sequence[tuple[int, str]]) -> bytes:
        """The keys have no accents, but of POLÍCIA_FEDERAL and POLICIA_FEDERAL people read the first."""
        out = []
        for movement, _ in entries:
            accented = max((name for same, name in entries if same == movement), key=lambda name: sum(not c.isascii() for c in name))
            out.append(self._chances(accented.split("&")[0].replace("_", " ").lower(), [(movement, 1.0, 0)]))
        return b"".join(out)

    @staticmethod
    def _keyed(values: dict[str, bytes], extra: list[bytes] | None, size: int) -> bytes:
        keys = [fnv1a64(key) for key in values]
        if len(set(keys)) != len(keys):
            raise ValueError("Two entries have the same key.")
        order = np.argsort(np.array(keys, np.uint64))
        ordered = [list(values.values())[i] for i in order]
        ends = np.cumsum([len(value) // size for value in ordered]).astype("<u4")
        return (
            struct.pack("<I", len(keys)) + np.array(keys, "<u8")[order].tobytes() + ends.tobytes()
            + (b"".join(extra[i] for i in order) if extra else b"") + b"".join(ordered)
        )  # fmt: skip

    def _names(self) -> bytes:
        """For each name: its movement, how the network numbers it, how much people use it, what the rules need to know about
        the sign, who it goes from and to (12 is from the speaker to the listener), and the text."""
        out = [struct.pack("<I", len(self.shown))]
        movements: dict[int, int] = {}
        for movement, name in self.shown:
            use = self.candidates._option(movement, "", {}, sense=False).features[FEATURES.index("use")]
            sign = self.vocabulary.signs.get(movement, RARE_SIGN)
            usual = self.candidates.dictionary.names[movement]
            way, text = int("".join(way_of(usual) or "0")), name.encode()
            same = movements.setdefault(movement, len(movements))
            out.append(struct.pack("<HHBBBB", same, sign, round(use * 255), traits(usual), way, len(text)) + text)
        return b"".join(out)

    def _accents(self) -> bytes:
        out = [struct.pack("<I", len(self.accents.of))]
        for word, sure in self.accents.of.values():
            out.append(struct.pack("<BB", sure, len(word.encode())) + word.encode())
        return b"".join(out)


def traits(sign: str) -> int:
    """The same bits as `SignTraits` in LibrasSignChoices.cs."""
    known = (
        denies(sign), sign.startswith("NÃO_"), sign == "NÃO", sign == NAME_SIGN, sign in JOINING, BOTH_WAYS in sign, sign == LACKING,
    )  # fmt: skip
    return sum(1 << bit for bit, has in enumerate(known) if has)


def _said_by(run: Run, sense: Sense) -> str:
    return " ".join(run[sense.at : sense.at + sense.size])


def _forms(written: str) -> list[str]:
    """What the name of a sign can be: of an expression, all of it or one of its words."""
    if " " in written:
        return [written.upper().replace(" ", "_"), *(form for word in written.split() for form in _forms(word))]
    if not written:
        return []
    word, base = written.upper(), lemma(written).upper()
    forms = [base, word] if re.search(r".[AEIOÔ]R$", base) else [word, base]
    return list(dict.fromkeys(forms))


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--model", type=Path, required=True)
    parser.add_argument("--lexicon", type=Path, required=True)
    parser.add_argument("--pack", type=Path, required=True)
    parser.add_argument("--out", type=Path, required=True)
    parser.add_argument("--version", required=True)
    parser.add_argument("--examples", type=Path)
    args = parser.parse_args()
    args.out.mkdir(parents=True, exist_ok=True)
    translator = Translator.load(args.model, args.lexicon, args.pack)
    sizes = translator.net.sizes
    settings = {"version": args.version, "layers": sizes["pickers"], "heads": sizes["heads"], "size": sizes["size"]}
    export_network(translator.net, args.out, settings)
    names = json.loads(args.pack.read_text(encoding="utf-8"))["signs"]
    lexicon = Lexicon(translator, names)
    content = lexicon.write(translator.words)
    (args.out / "lexicon.bin.gz").write_bytes(gzip.compress(content, 9, mtime=0))
    for path in sorted(args.out.iterdir()):
        print(f"{path.name}: {path.stat().st_size / 1e6:.1f} MB")
    print(f"{len(translator.words)} words, {len(lexicon.shown)} signs, {len(content) / 1e6:.1f} MB of candidates in memory")
    if args.examples:
        sentences = [line.split("\t")[0] for line in args.examples.read_text(encoding="utf-8").splitlines()]
        lines = [f"{text}\t{said(found[0], lexicon)}\n" for text, found in zip(sentences, translator(sentences))]
        args.examples.write_text("".join(lines), encoding="utf-8")


def said(translation: Translation, lexicon: Lexicon) -> str:
    """The signs, and the words shown as they are after "=". Empty when the translation loses something."""
    names, plain = [], [normal(token) for token in translation.tokens]
    for pick in translation.picks if translation.complete else []:
        at = pick.place - 1
        written = " ".join(plain[at : at + pick.words]) if pick.place else ""
        if pick.place and pick.words == 1 and is_first_person(plain, at):
            written = lexicon.candidates.verb_of(written) or written
        names.append(f"={translation.tokens[at]}" if pick.movement is None else lexicon.name(pick.movement, written))
    return " ".join(names)


if __name__ == "__main__":
    main()
