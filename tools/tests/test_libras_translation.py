from __future__ import annotations

import random
import re
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "libras_translation"))

pytest.importorskip("numpy")
from corpus import Movements, for_test
from service_sentences import SLOT, SLOTS, fill, sentences, templates
from text_tokens import tokens

FIXTURES = Path(__file__).resolve().parents[2] / "tests" / "SignBridge.Tests" / "Fixtures"
EXAMPLES = [line.split("\t") for line in (FIXTURES / "portuguese-tokens.tsv").read_text(encoding="utf-8").splitlines()]
MOVEMENTS = Movements(
    {
        "MÉDICO": [10, 1.0], "DOUTOR": [10, 1.0], "NÃO_TER": [11, 1.0], "TER": [12, 1.0], "AJUDAR": [13, 1.0],
        "1S_AJUDAR_2S": [14, 1.0], "FEBRE": [15, 1.0], "VOCÊ": [16, 1.0], "TCHAU": [17, 1.0], "LOGO": [18, 1.0],
        "ATÉ": [19, 1.0], "HOJE": [20, 1.0], "EU": [21, 1.0],
    }
)  # fmt: skip


@pytest.mark.parametrize(("text", "expected"), EXAMPLES)
def test_tokens_are_the_ones_the_server_reads(text, expected):
    assert " ".join(tokens(text)) == expected


def test_copies_of_a_sentence_stay_on_the_same_side_of_the_split():
    assert for_test("Você tem febre?") == for_test("você tem febre.")


def test_names_with_the_same_clip_are_one_movement():
    assert MOVEMENTS["MÉDICO"] == MOVEMENTS["DOUTOR"]
    assert MOVEMENTS["MÉDICO"] != MOVEMENTS["FEBRE"]


def test_a_direction_the_dictionary_lacks_is_the_plain_verb():
    assert MOVEMENTS["1S_AJUDAR_2S"] != MOVEMENTS["AJUDAR"]
    assert MOVEMENTS["3S_AJUDAR_1S"] == MOVEMENTS["AJUDAR"]
    assert MOVEMENTS["GABRIEL"] is None


def test_every_template_uses_slots_that_exist_and_signs_in_capitals():
    known = set(SLOTS) | {"nome", "n", "m", "h", "dia", "preco"}
    for ways, signs in templates():
        for way in ways:
            slots = {slot for _, slot in SLOT.findall(way)}
            assert {slot.rstrip("2") for slot in slots} <= known, way
        for sign in SLOT.sub("", signs).split():
            assert sign.upper() == sign and re.fullmatch(r"[^\W\d_](.*[\w)])?|\d+\w*", sign), f"{ways[0]}: {sign}"


def test_no_way_of_speaking_has_two_translations():
    seen: dict[str, str] = {}
    for ways, signs in templates():
        for way in ways:
            assert seen.setdefault(way, signs) == signs, way


def test_a_filled_sentence_and_its_signs_say_the_same_thing():
    text, signs = fill("{o:prof} atende {em:local}?", "{prof} ATENDER {local}", random.Random(3), ["Ana"])
    article, person = text.split(" atende ")[0].split(" ", 1)
    word = next(word for word in SLOTS["prof"] if (word.article, word.text) == (article.lower(), person))
    assert signs.startswith(word.signs + " ATENDER ")


def test_a_slot_the_sentence_does_not_have_is_left_out_of_the_signs():
    assert fill("Chegou!", "{prof} CHEGAR", random.Random(0), ["Ana"]) == ("Chegou!", "CHEGAR")


def test_sentences_are_the_same_every_time_and_keep_their_numbers():
    first = sentences(1, ["Ana", "João"], each=2)
    assert first == sentences(1, ["Ana", "João"], each=2)
    for text, signs in first:
        numbers = {word for word in tokens(text) if word.isdigit()}
        assert numbers <= set(re.findall(r"\d+", signs)) | {"1"}, (text, signs)


def test_candidates_come_from_use_from_runs_of_words_and_from_names():
    pytest.importorskip("simplemma")
    from candidates import Candidates, Dictionary, learn_tables

    def signs(text: str) -> list[int]:
        return [MOVEMENTS[name] for name in text.split()]

    talks = [
        ("você tem febre", "VOCÊ TER FEBRE"), ("não tem médico", "NÃO_TER MÉDICO"), ("eu tenho febre", "EU TER FEBRE"),
        ("hoje não tem médico", "HOJE NÃO_TER MÉDICO"), ("não tem hoje", "NÃO_TER HOJE"), ("você tem médico", "VOCÊ TER MÉDICO"),
        ("até logo", "TCHAU"), ("até hoje", "ATÉ HOJE"), ("eu tenho médico", "EU TER MÉDICO"),
        ("não tem febre", "NÃO_TER FEBRE"), ("até logo", "TCHAU"), ("até logo", "TCHAU"),
    ]  # fmt: skip
    tables = learn_tables([(text.split(), signs(translation)) for text, translation in talks])
    candidates = Candidates(tables, Dictionary(MOVEMENTS, tables.uses, {}), {("dona",): signs("VOCÊ")})

    def found(sentence: str) -> list[set[int]]:
        return [{option.movement for option in options} for options in candidates.of_sentence(tokens(sentence))[1:]]

    assert MOVEMENTS["FEBRE"] in found("Febre?")[0]
    assert MOVEMENTS["NÃO_TER"] in found("não tem médico")[0] | found("não tem médico")[1]
    assert MOVEMENTS["DOUTOR"] in found("doutores")[0], "by the lemma and the name"
    assert found("dona") == [{MOVEMENTS["VOCÊ"]}], "by the list of expressions"
    assert found("Gabriela") == [set()], "a name has no sign: it is spelled"
