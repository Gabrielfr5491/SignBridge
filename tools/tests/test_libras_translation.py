from __future__ import annotations

import collections
import json
import random
import re
import sys
from pathlib import Path

import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "libras_translation"))

pytest.importorskip("numpy")
pytest.importorskip("simplemma")
from compare_clips import movements_in
from corpus import Movements, for_test
from service_sentences import SLOT, SLOTS, fill, sentences, templates
from text_tokens import tokens

FIXTURES = Path(__file__).resolve().parents[2] / "tests" / "SignBridge.Tests" / "Fixtures"


def fixture(name: str) -> list[list[str]]:
    return [line.split("\t") for line in (FIXTURES / name).read_text(encoding="utf-8").splitlines()]


EXAMPLES = fixture("portuguese-tokens.tsv")
SIGNS = {
    "MÉDICO": [10, 1.0], "DOUTOR": [10, 1.0], "NÃO_TER": [11, 1.0], "TER": [12, 1.0], "AJUDAR": [13, 1.0],
    "1S_AJUDAR_2S": [14, 1.0], "FEBRE": [15, 1.0], "VOCÊ": [16, 1.0], "TCHAU": [17, 1.0], "LOGO": [18, 1.0],
    "ATÉ": [19, 1.0], "HOJE": [20, 1.0], "EU": [21, 1.0], "BOM": [22, 1.0], "NÃO_BOM": [23, 1.0], "ONDE": [24, 1.0],
    "DE_NADA": [25, 1.0], "NADA": [26, 1.0], "SE": [27, 1.0], "2S_AJUDAR_1S": [28, 1.0], "ACORDO": [29, 1.0],
    "ACORDAR": [30, 1.0], "NOME": [31, 1.0], "CHAMAR": [32, 1.0], "CONVERSAR": [33, 1.0], "NÃO_ACORDAR": [34, 1.0],
    "ACORDAR&ACORDO": [35, 1.0], "QUANDO": [36, 1.0], "IR": [37, 1.0], "ACORDO&COMBINAR": [38, 1.0],
}  # fmt: skip
MOVEMENTS = Movements(SIGNS)
TALKS = [
    ("você tem febre", "VOCÊ TER FEBRE"), ("não tem médico", "NÃO_TER MÉDICO"), ("eu tenho febre", "EU TER FEBRE"),
    ("hoje não tem médico", "HOJE NÃO_TER MÉDICO"), ("não tem hoje", "NÃO_TER HOJE"), ("você tem médico", "VOCÊ TER MÉDICO"),
    ("até logo", "TCHAU"), ("até hoje", "ATÉ HOJE"), ("eu tenho médico", "EU TER MÉDICO"),
    ("não tem febre", "NÃO_TER FEBRE"), ("até logo", "TCHAU"), ("até logo", "TCHAU"),
]  # fmt: skip


@pytest.mark.parametrize(("text", "expected"), EXAMPLES)
def test_tokens_are_the_ones_the_server_reads(text, expected):
    assert " ".join(tokens(text)) == expected


def test_names_whose_clips_differ_are_different_movements():
    keys = {"RG": [90, 2.0], "IDENTIDADE": [90, 2.0], "HIPOPÓTAMO": [90, 2.0], "ZOOLÓGICO": [70, 1.0]}
    movements = Movements(keys, different=[["HIPOPÓTAMO"]])
    assert movements["RG"] == movements["IDENTIDADE"]
    assert len({movements[name] for name in ("RG", "HIPOPÓTAMO", "ZOOLÓGICO")}) == 3


def test_clips_of_one_movement_differ_only_by_rounding(tmp_path):
    turned = {"name": "Hand", "values": [0.0, 0.5, 0.25]}
    clips = {
        "a": [turned],
        "b": [turned | {"values": [0.0, 0.5001, 0.25]}],
        "c": [turned | {"values": [0.0, 0.6, 0.25]}],
        "d": [turned | {"name": "Head"}],
        "e": [turned | {"values": [0.0, 0.5]}],
    }
    paths = [tmp_path / name for name in clips]
    for path in paths:
        path.write_text(json.dumps({"tracks": clips[path.name]}), encoding="utf-8")
    assert movements_in(paths) == [0, 0, 1, 2, 3]


def test_copies_of_a_sentence_stay_on_the_same_side_of_the_split():
    assert for_test("Você tem febre?") == for_test("você tem febre.")


def test_names_with_the_same_clip_are_one_movement():
    assert MOVEMENTS["MÉDICO"] == MOVEMENTS["DOUTOR"]
    assert MOVEMENTS["MÉDICO"] != MOVEMENTS["FEBRE"]


def test_a_direction_the_dictionary_lacks_is_the_plain_verb():
    assert MOVEMENTS["1S_AJUDAR_2S"] != MOVEMENTS["AJUDAR"]
    assert MOVEMENTS["3S_AJUDAR_1S"] == MOVEMENTS["AJUDAR"]
    assert MOVEMENTS["GABRIEL"] is None


def test_a_form_of_a_word_the_dictionary_lacks_is_its_base_form():
    assert MOVEMENTS["FEBRES"] == MOVEMENTS["FEBRE"]
    assert MOVEMENTS["CONVERSEI"] == MOVEMENTS["CONVERSAR"]
    assert MOVEMENTS["SEI"] is None, "a short word may be anything"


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


def signs(text: str) -> list[int]:
    return [MOVEMENTS[name] for name in text.split()]


@pytest.fixture(scope="module")
def tables():
    from candidates import learn_tables

    return learn_tables([(text.split(), signs(translation)) for text, translation in TALKS])


@pytest.fixture(scope="module")
def candidates(tables):
    from candidates import Candidates, Dictionary

    return Candidates(tables, Dictionary(MOVEMENTS, tables.uses, {}), {("dona",): {MOVEMENTS["VOCÊ"]: "VOCÊ"}})


def found(candidates, sentence: str) -> list[set[int]]:
    return [{option.movement for option in options} for options in candidates.of_sentence(tokens(sentence))[1:]]


def test_candidates_come_from_use_from_runs_of_words_and_from_names(candidates):
    assert MOVEMENTS["FEBRE"] in found(candidates, "Febre?")[0]
    assert MOVEMENTS["NÃO_TER"] in set.union(*found(candidates, "não tem médico")[:2])
    assert MOVEMENTS["DOUTOR"] in found(candidates, "doutores")[0], "by the lemma and the name"
    assert found(candidates, "dona") == [{MOVEMENTS["VOCÊ"]}], "by the list of expressions"
    assert found(candidates, "Gabriela") == [set()], "a name has no sign: it is spelled"


def test_only_what_the_avatar_can_sign_is_a_candidate(tables):
    from candidates import Candidates, Dictionary

    of_dona = {("dona",): {MOVEMENTS["VOCÊ"]: "VOCÊ"}}
    fewer = Candidates(tables, Dictionary(MOVEMENTS, tables.uses, {}), of_dona, set(signs("FEBRE TER")))
    assert set().union(*found(fewer, "dona você não tem febre até logo de nada")) == set(signs("FEBRE TER"))


def with_senses(tables, tmp_path, text: str):
    from candidates import LONGEST_PHRASE, Candidates, Dictionary
    from senses import read_senses

    path = tmp_path / "senses.txt"
    path.write_text(text, encoding="utf-8")
    senses = read_senses(MOVEMENTS, LONGEST_PHRASE, path)
    expressions = {("acordo", "bom", "hoje"): {MOVEMENTS["BOM"]: "BOM"}}
    return Candidates(tables, Dictionary(MOVEMENTS, tables.uses, {}), expressions, senses=senses)


def test_the_list_of_senses_can_be_compared_with_what_people_signed(tmp_path):
    from candidates import LONGEST_PHRASE
    from check_senses import uses
    from corpus import Pair
    from senses import read_senses

    path = tmp_path / "senses.txt"
    path.write_text("(um) acordo | ACORDO&COMBINAR\nacordo (cedo) | ACORDAR\n", encoding="utf-8")
    people = [("Um acordo.", "ACORDO"), ("Tem um acordo hoje.", "TER ACORDAR"), ("Acordo cedo.", "ACORDAR"), ("Bom dia.", "BOM_DIA")]
    pairs = [Pair(text, tuple(signs.split()), False) for text, signs in people]
    found = uses(pairs, read_senses(MOVEMENTS, LONGEST_PHRASE, path), MOVEMENTS)
    assert {name: [agrees for agrees, _ in pairs] for name, pairs in found.items()} == {
        "ACORDO&COMBINAR": [MOVEMENTS["ACORDO"] == MOVEMENTS["ACORDO&COMBINAR"], False], "ACORDAR": [True],
    }  # fmt: skip


def test_the_words_around_choose_the_sign_of_a_word_with_two_senses(tables, tmp_path):
    lists = with_senses(tables, tmp_path, "(o _,bom) acordo / (um) acordo | ACORDO&COMBINAR\nacordo (cedo) / acordo | ACORDAR\n")
    assert names_of(lists, "o bom acordo")[2] == ["ACORDO&COMBINAR"]
    assert names_of(lists, "acordo cedo")[0] == ["ACORDAR"]
    assert names_of(lists, "o acordo cedo")[1] == ["ACORDAR"], "of two that need as many words, the last one"
    assert names_of(lists, "o acordo bom hoje")[1] == ["ACORDO&COMBINAR", "BOM"], "a longer expression still counts"
    assert len(names_of(lists, "acorda")[0]) > 1, "nothing around"


def test_a_sense_of_several_words_says_all_of_them(tables, tmp_path):
    from dataset import rows

    lists = with_senses(tables, tmp_path, "tem febre | FEBRE\nfebre hoje | HOJE\n")
    assert names_of(lists, "você tem febre hoje") == [["VOCÊ"], ["FEBRE"], [], ["HOJE"]]
    assert [row.itself for row in rows(tokens("você tem febre hoje"), lists, {})] == [None, 1, None, None, 1]
    assert said(lists, "tem febre hoje") == [{"FEBRE"}]
    assert should_say(lists, "você tem febre hoje") == [1, 2, 4], "even if people often leave the word out"


def test_a_negation_is_a_sign_and_never_letters(candidates):
    from dataset import rows

    assert [row.itself is None for row in rows(tokens("Não, Gabriela não acorda"), candidates, {})[1:]] == [True, True, False, True, False]


def test_a_sense_that_the_avatar_cannot_sign_changes_nothing(tables, tmp_path):
    from candidates import Candidates, Dictionary

    lists = with_senses(tables, tmp_path, "tem febre | FEBRE\n")
    fewer = Candidates(tables, Dictionary(MOVEMENTS, tables.uses, {}), {}, set(signs("TER")), lists.senses)
    assert names_of(fewer, "tem febre") == [["TER"], []]


@pytest.mark.parametrize(
    ("pattern", "expected"),
    [
        ("(febre _,não) baixar,baixou", ["febre [baixar]", "febre [baixou]", "febre não [baixar]", "febre não [baixou]"]),
        ("apagar a,_ luz", ["[apagar a luz]", "[apagar luz]"]),
        ("conta (de luz,água)", ["[conta] de luz", "[conta] de água"]),
        ("(a) conta (, por favor)", ["a [conta] , por favor"]),
        ("acabou (.,!)", ["[acabou] .", "[acabou] !"]),
    ],
)
def test_a_pattern_stands_for_every_run_of_its_words(pattern, expected):
    from senses import runs

    def shown(run, at, size):
        return " ".join([*run[:at], f"[{' '.join(run[at : at + size])}]", *run[at + size :]])

    assert sorted(shown(*one) for one in runs(pattern)) == sorted(expected)


def test_two_lines_that_give_one_word_two_signs_are_a_mistake(tables, tmp_path):
    with pytest.raises(ValueError, match="o acordo"):
        with_senses(tables, tmp_path, "(o) acordo | ACORDO\n(o) acordo | ACORDAR\n")
    with pytest.raises(ValueError, match="6 words"):
        with_senses(tables, tmp_path, "(hoje eu não tenho um bom) acordo | ACORDO\n")


def test_the_avatar_has_every_sign_of_the_list_of_senses():
    from candidates import LONGEST_PHRASE
    from senses import read_senses

    names = json.loads((FIXTURES.parents[2] / "models" / "avatar-signs" / "signs.json").read_text(encoding="utf-8"))["signs"]
    assert len(read_senses(Movements({name: [i, 1.0] for i, name in enumerate(names)}), LONGEST_PHRASE)) > 1000


@pytest.mark.parametrize(
    ("typed", "read"),
    [
        ("voce tem febre", "você tem febre"),
        ("Nao", "Não"),
        ("VOCE ESTA BEM", "VOCÊ ESTÁ BEM"),
        ("a senhora esta bem", "a senhora esta bem"),
        ("você sabe quem esta aqui", "você sabe quem esta aqui"),
        ("voce conhece o Cade", "você conhece o Cade"),
    ],
)
def test_accents_come_back_only_when_there_is_no_doubt(typed, read):
    pytest.importorskip("wordfreq")
    from accents import Accents

    assert " ".join(Accents.of_words(["você", "não", "está", "cadê"]).restore(typed.split())) == read


@pytest.mark.parametrize(("text", "denied", "asked", "parted"), fixture("libras-musts.tsv"))
def test_denials_and_questions_are_the_ones_the_server_finds(text, denied, asked, parted):
    from musts import denials, parts, question_at

    words = [token.lower() for token in tokens(text)]
    assert " ".join(f"{start}-{end}" for start, end in parts(words)) == parted
    assert " ".join(f"{at}:{first}-{end}" for at, first, end in denials(words)) == denied
    assert " ".join(map(str, question_at(words))) == asked


@pytest.mark.parametrize(("text", "at", "who", "first"), fixture("libras-verbs.tsv"))
def test_who_does_what_to_whom_is_what_the_server_finds(text, at, who, first):
    from verbs import is_first_person, people

    words = [token.lower() for token in tokens(text)]
    assert ">".join(people(words, int(at))) == who
    assert " ".join(str(i) for i in range(len(words)) if is_first_person(words, i)) == first


def names_of(candidates, sentence: str) -> list[list[str]]:
    return [[option.name for option in options] for options in candidates.of_sentence(tokens(sentence))[1:]]


def test_a_verb_goes_the_way_the_pronouns_say(candidates):
    assert {"AJUDAR", "2S_AJUDAR_1S"} == set(names_of(candidates, "você me ajuda")[2])
    assert {"AJUDAR", "1S_AJUDAR_2S"} == set(names_of(candidates, "eu te ajudo")[2])
    assert {"AJUDAR", "2S_AJUDAR_1S"} == set(names_of(candidates, "ele me ajuda")[2])
    assert {"AJUDAR", "1S_AJUDAR_2S", "2S_AJUDAR_1S"} == set(names_of(candidates, "ajudar")[0])


def test_after_eu_a_word_that_could_be_a_noun_is_the_verb(candidates):
    assert "ACORDO" in names_of(candidates, "o acordo é bom")[1]
    assert set(names_of(candidates, "eu acordo hoje")[1]) == {"ACORDAR", "NÃO_ACORDAR"}, "nor the noun's ACORDAR&ACORDO"
    assert names_of(candidates, "eu gosto")[1] == [], "a verb without a sign stays as it was"


def test_a_form_of_a_verb_that_no_list_knows_gets_the_signs_of_the_verb(candidates):
    assert names_of(candidates, "conversada")[0] == ["CONVERSAR"]
    assert names_of(candidates, "eu converso")[1] == ["CONVERSAR"]
    assert names_of(candidates, "desajudada")[0] == [], "a verb without a sign gives nothing"


def test_a_sign_seen_next_to_a_word_only_once_is_an_accident():
    from candidates import Candidates, Dictionary, Tables

    logo, converse = MOVEMENTS["LOGO"], MOVEMENTS["CONVERSAR"]
    form = {"modéstia": [(logo, 0.8, 0.8)], "recado": [(logo, 0.9, 2.0)], "conversadeira": [(converse, 0.9, 1.0)]}
    lists = Candidates(Tables(form, {}, {}), Dictionary(MOVEMENTS, collections.Counter(), {}), {})
    assert names_of(lists, "modéstia")[0] == []
    assert names_of(lists, "recado")[0] == ["LOGO"]
    assert names_of(lists, "conversadeira")[0] == ["CONVERSAR"], "unless they look alike"


def of_use(seen: dict[str, dict[str, tuple[float, float]]]):
    """The candidates when people used those signs, with that share and that many times, for each word."""
    from candidates import Candidates, Dictionary, Tables

    form = {word: [(MOVEMENTS[name], *often) for name, often in names.items()] for word, names in seen.items()}
    return Candidates(Tables(form, {}, {}), Dictionary(MOVEMENTS, collections.Counter(), {}), {})


def test_a_small_word_does_not_give_the_sign_of_a_verb_that_comes_with_it():
    """People sign 1S_PEDIR_2S for "preciso de ajuda", and then "de" seems to say it."""
    often = (0.2, 50.0)
    lists = of_use({"de": {"1S_AJUDAR_2S": often, "NOME": often}, "mas": {"NÃO_TER": often}, "vou": {"NÃO_ACORDAR": often}})
    assert names_of(lists, "de mas vou") == [["NOME"], [], ["IR"]]
    lists = of_use({"não": {"NÃO_TER": often, "NÃO_ACORDAR": often}, "ajudo": {"1S_AJUDAR_2S": often}})
    assert names_of(lists, "não") == [["NÃO_TER"]]
    assert "1S_AJUDAR_2S" in names_of(lists, "ajudo")[0]


def test_a_sign_that_denies_something_else_is_an_accident():
    """People sign NÃO_USAR for "não uso facebook", and "facebook" does not say it."""
    few, often = (0.05, 9.0), (0.2, 9.0)
    lists = of_use({"facebook": {"NÃO_ACORDAR": few}, "desperto": {"NÃO_ACORDAR": few, "ACORDAR": often}})
    assert names_of(lists, "facebook desperto") == [[], ["ACORDAR", "NÃO_ACORDAR"]]
    assert names_of(of_use({"recusado": {"NÃO_BOM": often}}), "recusado") == [["NÃO_BOM"]], "people often say it so"
    assert "NÃO_ACORDAR" in names_of(lists, "acorda")[0], "its own verb"


def said(candidates, sentence: str) -> list[set[str]]:
    """The signs that can say each thing the translation has to keep."""
    from candidates import SLOTS as WIDE
    from dataset import rows_of
    from musts import musts

    words = tokens(sentence)
    options = rows_of(words, candidates.of_sentence(words), {}, candidates.with_sense(words))

    def name(pick: int) -> str:
        option = options[pick // WIDE].options[pick % WIDE]
        return option.name if option else words[pick // WIDE - 1]

    return [{name(pick) for pick in picks} for picks in musts(words, options)]


def test_numbers_names_negations_and_the_question_cannot_be_left_out(candidates):
    assert said(candidates, "Você tem febre hoje") == []
    assert said(candidates, "Gabriela tem 39 hoje") == [{"Gabriela"}, {"39"}]
    assert said(candidates, "Onde tem médico?") == [{"ONDE"}]
    assert said(candidates, "Hoje não tem médico") == [{"NÃO_TER"}]
    assert said(candidates, "De nada") == [{"DE_NADA", "NADA"}]


def test_an_expression_with_a_number_does_not_say_the_number():
    from candidates import Candidates, Dictionary, Tables

    expressions = {("doutor", "#"): signs("MÉDICO"), ("#", "febre"): signs("FEBRE")}
    lists = Candidates(Tables({}, {}, {}), Dictionary(MOVEMENTS, collections.Counter(), {}), expressions)
    assert said(lists, "doutor 50") == [{"50"}]
    assert said(lists, "1 febre") == [{"1", "FEBRE"}], "only 1 is said by the thing itself"


def test_the_letter_of_a_size_or_a_room_is_said_and_an_article_is_not(candidates):
    assert said(candidates, "A sala A") == [{"sala"}, {"A"}]
    assert said(candidates, "A sala é o médico") == [{"sala"}]
    assert said(candidates, "E o médico? A febre? É O MÉDICO E A FEBRE") == []


def test_words_that_people_often_leave_out_are_not_insisted_on():
    from kept import droppable

    seen = {"de": (80, 100), "banheiro": (2, 100), "estou": (9, 10), "está": (60, 100), "bolsa": (0, 3)}
    words = ["de", "banheiro", "estou", "estavam", "bolsa", "crachá"]
    assert droppable(words, seen) == {"de", "estou", "estavam"}, "a new word counts as the other forms of it"
    seen = {"tem": (30, 100), "lenta": (30, 100), "conta": (30, 100), "sobretudo": (50, 100)}
    assert droppable(seen, seen) == {"tem", "sobretudo"}, "only a common word says little, and even so not the bill"
    seen = {"respire": (3, 3), "sobretudo": (3, 3), "exceto": (50, 100)}
    assert droppable(seen, seen, {"respire", "exceto"}) == {"sobretudo", "exceto"}, "3 sentences do not tell, but its own sign does"


def test_what_people_leave_out_is_counted_word_by_word(tables):
    from candidates import Candidates, Dictionary
    from dataset import rows, targets
    from kept import said_words

    lists = Candidates(tables, Dictionary(MOVEMENTS, tables.uses, {}), {("não", "tem"): signs("NÃO_TER")})

    def kept(text: str, translation: str) -> str:
        words, names = tokens(text), translation.split()
        found = rows(words, lists, {})
        wanted = targets(words, found, [(name, MOVEMENTS[name]) for name in names])
        return " ".join(word for word, said in zip(words, said_words(words, names, found, wanted)) if said)

    assert kept("você tem febre", "VOCÊ FEBRE") == "você febre"
    assert kept("não tem febre", "NÃO_TER FEBRE") == "não tem febre", "a sign of an expression says all its words"
    assert kept("vou lavar as mãos", "LAVAR_MÃO") == "lavar mãos", "and one that joins two words says both"
    assert kept("escovei os dentes", "ESCOVAR&DENTE") == "escovei dentes"
    assert kept("nós somos bons", "NÓS BOM") == "nós bons"


def should_say(candidates, sentence: str) -> list[int]:
    from candidates import SLOTS as WIDE
    from dataset import rows_of
    from musts import shoulds

    words = tokens(sentence)
    found = rows_of(words, candidates.of_sentence(words), {}, candidates.with_sense(words))
    needed = shoulds(words, found, {"tem", "de", "vai", "vamos", "até", "ter", "acabou", "acabaram"})
    return [max(picks) // WIDE for picks in needed]


def test_the_other_words_with_a_sign_should_be_said_too(candidates):
    assert should_say(candidates, "Você tem febre hoje?") == [1, 3, 4]
    assert should_say(candidates, "Gabriela tem 39 de febre") == [5], "names and numbers have a stronger rule"
    assert should_say(candidates, "Você tem febre, não tem?") == [1, 3], "a tag question adds nothing"
    assert should_say(candidates, "Você não acorda hoje") == [1, 3, 4], "NÃO_ACORDAR says the negation, which has its own rule"


def test_two_words_with_the_same_sign_are_said_by_one(candidates):
    """ "25 anos de idade" is 25 ANO&IDADE, said once. But "dor de cabeça e dor de barriga" has two."""
    from candidates import SLOTS as WIDE
    from candidates import Candidates, Dictionary, Tables
    from dataset import rows_of
    from musts import shoulds

    seen = {
        "febril": [(MOVEMENTS["FEBRE"], 0.9, 9.0)],
        "dona": [(MOVEMENTS["VOCÊ"], 0.9, 9.0)],
        "acordo": [(MOVEMENTS["ACORDAR"], 0.9, 9.0), (MOVEMENTS["VOCÊ"], 0.5, 9.0)],
    }
    lists = Candidates(Tables(seen, {}, {}), Dictionary(MOVEMENTS, collections.Counter(), {}), {})

    def places(sentence: str) -> list[set[int]]:
        words = tokens(sentence)
        return [{pick // WIDE for pick in picks} for picks in shoulds(words, rows_of(words, lists.of_sentence(words), {}), set())]

    assert places("febre febril") == [{1, 2}, {1, 2}]
    assert places("febre febre") == [{1}, {2}]
    assert places("dona acordo") == [{1, 2}, {2}], "VOCÊ comes with that verb, and does not say it"


def test_a_run_of_words_does_not_say_the_one_that_people_sign_apart():
    """ "Suco de laranja" is learned as the fruit, and not the color, but the juice has a sign of its own."""
    from candidates import SLOTS as WIDE
    from candidates import Candidates, Dictionary, Tables, signed_apart
    from dataset import rows_of
    from musts import shoulds

    fever, doctor, you, bye = (MOVEMENTS[name] for name in ("FEBRE", "MÉDICO", "VOCÊ", "TCHAU"))
    form = {"febre": [(fever, 0.9, 9.0)], "médico": [(doctor, 0.9, 9.0)], "logo": [(you, 0.05, 1.0)]}
    phrase = {("febre", "de", "médico"): [(doctor, 1.0, 3.0)], ("até", "logo"): [(bye, 1.0, 3.0)]}
    talks = [(["febre", "de", "médico"], [fever, doctor])] * 3 + [(["febre", "de", "médico"], [doctor])]
    tables = Tables(form, {}, phrase)
    tables.apart = signed_apart([*talks, (["até", "logo"], [bye]), (["até", "logo"], [bye, you])], tables)
    assert tables.apart == {(("febre", "de", "médico"), doctor): 0b001}, "the first word, 3 times in 4"
    lists = Candidates(tables, Dictionary(MOVEMENTS, collections.Counter(), {}), {})
    words = tokens("febre de médico")
    found = rows_of(words, lists.of_sentence(words), {})
    picks = [{(pick // WIDE, found[pick // WIDE].options[pick % WIDE]) for pick in one} for one in shoulds(words, found, {"de"})]
    said_by = [{(place, option.name) for place, option in one if option} for one in picks]
    assert said_by == [{(1, "FEBRE")}, {(1, "MÉDICO"), (3, "MÉDICO")}]


def test_a_sign_that_people_hardly_used_for_a_word_does_not_say_it():
    """In VLibrasBD a few sentences have SUA next to "boca", which does not say what to open."""
    from candidates import SLOTS as WIDE
    from candidates import Candidates, Dictionary, Tables, grade
    from dataset import rows_of
    from musts import shoulds

    seen = {"acordo": [(MOVEMENTS["VOCÊ"], 0.04, 5.0)], "médico": [(MOVEMENTS["VOCÊ"], 0.04, 5.0), (MOVEMENTS["LOGO"], 0.2, 5.0)]}
    lists = Candidates(Tables(seen, {}, {}), Dictionary(MOVEMENTS, collections.Counter(), {}), {})
    words = tokens("acordo médico")
    found = rows_of(words, lists.of_sentence(words), {})
    names = [{found[pick // WIDE].options[pick % WIDE] for pick in picks} for picks in shoulds(words, found, set())]
    assert [{option.name if option else "itself" for option in one} for one in names] == [
        {"ACORDO", "ACORDO&COMBINAR", "itself"}, {"MÉDICO", "LOGO", "itself"}
    ]  # fmt: skip
    assert grade(0.04) < grade(0.1)


@pytest.mark.parametrize(
    ("sentence", "places"),
    [
        ("você vai hoje", [1, 2, 3]), ("você vai lá", [1, 2]), ("vai para o médico", [1, 4]), ("vamos", [1]), ("ele vai?", [2]),
        ("você vai ter febre", [1, 4]), ("vai até o médico", [4]), ("vai logo", [2]),
    ],
)  # fmt: skip
def test_going_somewhere_is_said_and_what_is_going_to_happen_is_not(candidates, sentence, places):
    assert should_say(candidates, sentence) == places


@pytest.mark.parametrize(
    ("sentence", "places"),
    [
        ("o logo acabou", [2, 3]), ("acabou, volte logo", [1, 4]), ("acabaram os médicos", [1, 3]), ("acabou com a febre", [1, 4]),
        ("acabou de ter febre", [4]), ("acabou por ter febre", [4]), ("acabou tendo febre", [2, 3]), ("acabou não ter febre", [4]),
    ],
)  # fmt: skip
def test_what_is_over_is_said_and_what_has_just_happened_is_not(tables, sentence, places):
    from candidates import Candidates, Dictionary, Tables

    over = {word: [(MOVEMENTS["ATÉ"], 0.9, 2.0)] for word in ("acabou", "acabaram")}
    lists = Candidates(Tables(tables.form | over, tables.lemma, tables.phrase), Dictionary(MOVEMENTS, tables.uses, {}), {})
    assert should_say(lists, sentence) == places


def test_a_condition_should_keep_its_if(candidates):
    """People leave out most of the "se" of a text, but "se tiver febre" without it says that you have a fever."""
    from candidates import SLOTS as WIDE
    from dataset import rows_of
    from musts import shoulds

    def names(sentence: str) -> list[set[str]]:
        words = tokens(sentence)
        found = rows_of(words, candidates.of_sentence(words), {})
        needed = shoulds(words, found, {"se", "tem", "ela", "até", "quando", "tiver"})
        return [{found[pick // WIDE].options[pick % WIDE].name for pick in picks if pick % WIDE != found[pick // WIDE].itself} for picks in needed]

    assert names("Se tem febre") == [{"SE"}, {"FEBRE"}]
    assert names("Ela se cuida") == []
    assert names("Tem até hoje") == [{"ATÉ"}, {"HOJE"}]
    assert names("Até ela tem") == []
    assert names("Quando ela tiver febre") == [{"QUANDO"}, {"FEBRE"}]


def test_a_sentence_that_denies_nothing_gets_no_negative_sign(candidates):
    from musts import without_invented_negations

    def offered(sentence: str) -> set[str]:
        words = tokens(sentence)
        return {option.name for of_word in without_invented_negations(words, candidates.of_sentence(words)) for option in of_word}

    assert "NÃO_BOM" in offered("não é bom")
    assert "NÃO_BOM" not in offered("é bom")
    assert "BOM" in offered("é bom")


def test_a_negative_sign_seen_only_once_for_a_word_denies_nothing():
    from candidates import Candidates, Dictionary, Tables
    from musts import without_invented_negations

    seen = {"recusado": [(MOVEMENTS["NÃO_BOM"], 0.9, 3.0)], "estranho": [(MOVEMENTS["NÃO_BOM"], 0.9, 1.6)]}
    lists = Candidates(Tables(seen, {}, {}), Dictionary(MOVEMENTS, collections.Counter(), {}), {})
    words = ["recusado", "estranho"]
    assert [len(of_word) for of_word in without_invented_negations(words, lists.of_sentence(words))] == [0, 1, 0]


@pytest.mark.parametrize(
    ("sentence", "at", "names"),
    [
        ("não acordar", 1, "NÃO_ACORDAR"),
        ("não me acordar", 2, "NÃO_ACORDAR"),
        ("não estou acordando", 2, "NÃO_ACORDAR"),
        ("não vou mais acordar", 3, "NÃO_ACORDAR"),
        ("não vai se acordar", 3, "NÃO_ACORDAR"),
        ("não vou, acordar", 3, "ACORDAR ACORDAR&ACORDO NÃO_ACORDAR"),
        ("não quero acordar", 2, "ACORDAR ACORDAR&ACORDO NÃO_ACORDAR"),
        ("acordar", 0, "ACORDAR ACORDAR&ACORDO NÃO_ACORDAR"),
        ("não ajudar", 1, "1S_AJUDAR_2S 2S_AJUDAR_1S AJUDAR"),
        ("acordar não", 0, "ACORDAR ACORDAR&ACORDO NÃO_ACORDAR"),
        ("você me ajuda", 2, "2S_AJUDAR_1S"),
        ("eu te ajudo", 2, "1S_AJUDAR_2S"),
        ("você me ajudou", 2, "2S_AJUDAR_1S AJUDAR"),
        ("vou ajudar", 1, "1S_AJUDAR_2S AJUDAR"),
    ],
)
def test_the_sign_that_says_more_takes_the_place_of_the_others(candidates, sentence, at, names):
    """ "Não acorde" is NÃO_ACORDAR, never NÃO and ACORDAR; and "me ajuda" is 2S_AJUDAR_1S, not AJUDAR, when people sign it
    so. Here nobody did for "ajudou"."""
    from candidates import Candidates, Tables
    from musts import fullest

    seen = {"ajuda": "2S_AJUDAR_1S", "ajudo": "1S_AJUDAR_2S", "acordar": "NÃO_ACORDAR", "acordando": "NÃO_ACORDAR"}
    form = {word: [(MOVEMENTS[name], 0.5, 9.0)] for word, name in seen.items()}
    words = tokens(sentence)
    options = Candidates(Tables(form, {}, {}), candidates.dictionary, {}).of_sentence(words)
    assert " ".join(sorted(option.name for option in fullest(words, options)[at + 1])) == names


@pytest.mark.parametrize(
    ("sentence", "names"),
    [
        ("não acordo", ["", "NÃO_ACORDAR"]),
        ("não acordamos", ["NÃO", "ACORDAR ACORDAR&ACORDO NÃO_ACORDAR"]),
        ("não estou bom", ["NÃO", "NÃO_ESTAR", "BOM NÃO_BOM"]),
        ("não estou mais bom", ["NÃO", "NÃO_ESTAR", "", "BOM NÃO_BOM"]),
        ("não estou em casa", ["", "NÃO_ESTAR", "", ""]),
        ("não estou mais aqui", ["", "NÃO_ESTAR", "", ""]),
        ("não estou.", ["", "NÃO_ESTAR", ""]),
        ("não acordamos para acordar", ["NÃO", "ACORDAR ACORDAR&ACORDO NÃO_ACORDAR", "", "ACORDAR ACORDAR&ACORDO NÃO_ACORDAR"]),
        ("não acordo para acordar", ["", "NÃO_ACORDAR", "", "ACORDAR ACORDAR&ACORDO"]),
        ("não acordo, acordar", ["", "NÃO_ACORDAR", "", "ACORDAR ACORDAR&ACORDO NÃO_ACORDAR"]),
        ("não acordo nem acordar", ["", "NÃO_ACORDAR", "", "ACORDAR ACORDAR&ACORDO NÃO_ACORDAR"]),
    ],
)
def test_a_denial_has_the_sign_that_people_use_and_only_one(sentence, names):
    """NÃO_X takes the place of NÃO when people sign it for that word: "não estou cansado" is CANSADO NÃO, although the
    dictionary has NÃO_ESTAR, which they use for places. And "não devia mentir" does not deny "mentir" too."""
    from candidates import Candidates, Dictionary, Tables
    from musts import fullest

    names_of = Movements(SIGNS | {"NÃO": [39, 1.0], "NÃO_ESTAR": [40, 1.0]})
    seen = {"acordar": "NÃO_ACORDAR", "estou": "NÃO_ESTAR"}
    form = {word: [(names_of[name], 0.5, 9.0)] for word, name in seen.items()}
    words = tokens(sentence)
    options = Candidates(Tables(form, {}, {}), Dictionary(names_of, collections.Counter(), {}), {}).of_sentence(words)
    assert [" ".join(sorted(option.name for option in of_word)) for of_word in fullest(words, options)[1:]] == names


@pytest.mark.parametrize(
    ("sentence", "kept"),
    [
        ("não tem médico", True), ("não há médico", True), ("não estou com febre", True), ("não vou ter febre", True),
        ("não", True), ("não, médico", True), ("não médico", False), ("não acordo hoje", False), ("não estou bem", False),
        ("não sei", False), ("não me dá", False), ("não é bom", False),
    ],
)  # fmt: skip
def test_only_what_is_missing_is_denied_with_nao_ter(candidates, sentence, kept):
    """People sign NÃO_TER for 9 in 10 "não tem" and for half of the "não estou com", and nearly never before other verbs."""
    from musts import fullest

    words = tokens(sentence)
    options = [[], *([option] for option in [candidates._option(MOVEMENTS["NÃO_TER"], "NÃO_TER", {0: 0.9})] * len(words))]
    assert [option.name for option in fullest(words, options)[1]] == ["NÃO_TER"] * kept


def test_no_sign_that_denies_comes_from_no_word(candidates):
    from candidates import Option
    from musts import without_invented_negations

    words = tokens("não é bom")
    options = candidates.of_sentence(words)
    options[0] = [Option(MOVEMENTS[name], name, (0.0,) * 14) for name in ("NÃO_TER", "HOJE")]
    assert [option.name for option in without_invented_negations(words, options)[0]] == ["HOJE"]


@pytest.mark.parametrize(
    ("sentence", "names"),
    [
        ("Ajude hoje.", "HOJE"),
        ("Por favor, não ajude.", "HOJE"),
        ("Então ajude!", "HOJE"),
        ("Ajudo hoje.", "EU HOJE"),
        ("Ajudar cedo", "EU HOJE"),
        ("Hoje ajude", "EU HOJE"),
        ("...", "EU HOJE"),
    ],
)
def test_a_command_is_not_about_who_speaks(candidates, monkeypatch, sentence, names):
    from candidates import Option

    monkeypatch.setattr(candidates, "of_nothing", [Option(MOVEMENTS[name], name, (0.0,) * 14) for name in ("EU", "HOJE")])
    assert " ".join(option.name for option in candidates.of_sentence(tokens(sentence))[0]) == names


@pytest.fixture(scope="module")
def translator(candidates, tables):
    """A small network that was never trained: what it picks makes no sense, but the rules still hold."""
    torch = pytest.importorskip("torch")
    from dataset import Vocabulary
    from picker import Picker
    from translate import Translator

    torch.manual_seed(0)
    vocabulary = Vocabulary.of([text.split() for text, _ in TALKS], tables.uses, least=1)
    sizes = {"size": 32, "heads": 2, "inner": 48, "readers": 1, "pickers": 2, "small": 16}
    net = Picker(len(vocabulary.words) + 1, len(vocabulary.signs) + 3, **sizes)
    return Translator(net, vocabulary, candidates, {word for text, _ in TALKS for word in text.split()}, {"tem": (9, 10)})


def test_what_the_first_search_leaves_out_is_searched_for_once_more(translator):
    texts = ["Não tem médico hoje.", "Gabriela tem 39 hoje", "", "Você não tem febre, tem?"]
    first, second, nothing, last = translator(texts)
    assert first[0].complete and "NÃO_TER" in first[0].names
    assert second[0].complete and {"GABRIELA", "39"} <= set(second[0].names)
    assert last[0].complete and "NÃO_TER" in last[0].names
    assert nothing == []


class InOrder:
    """Stands for the network: it says the words in the order they are written, but would rather skip the one at `skipped`."""

    def __init__(self, skipped: int):
        self.skipped = skipped

    def eval(self):
        return self

    def encode(self, *inputs):
        return collections.namedtuple("Read", "words")(inputs[0])

    def decode(self, sentence, picked, mask):
        import torch
        from candidates import SLOTS as WIDE

        end = mask.shape[1] + 1
        scores = torch.full((*picked.shape, end * WIDE + 1), -30.0)
        for one, last in enumerate(picked[:, -1].tolist()):
            place = (last - 1) // WIDE + 1 if last else 1
            place += place == self.skipped
            scores[one, -1, self.skipped * WIDE] = -3.0
            scores[one, -1, place * WIDE] = 0.0
        return scores


def test_a_word_that_was_left_out_comes_back_in_its_place(translator):
    from translate import INSISTENCE, Translator

    hurried = Translator(InOrder(skipped=2), translator.vocabulary, translator.candidates, translator.words, {})

    def likeliest(insistence: float) -> list[str]:
        return max(hurried._search([tokens("você febre hoje")], 3, insistence)[0], key=lambda one: one.score).names

    assert likeliest(0.0) == ["VOCÊ", "HOJE"]
    assert likeliest(INSISTENCE) == ["VOCÊ", "FEBRE", "HOJE"]


class LastPartFirst(InOrder):
    """Would rather say "você tem médico" before "não tem febre"."""

    WANTED = (5, 6, 7, 1, 3)

    def encode(self, *inputs):
        return collections.namedtuple("Read", "empty")(inputs[3].flatten(1) == 0)

    def decode(self, sentence, picked, mask):
        import torch
        from candidates import SLOTS as WIDE

        end = mask.shape[1] + 1
        scores = torch.full((*picked.shape, end * WIDE + 1), -30.0)
        scores[:, :, :-1] -= torch.arange(WIDE).repeat(end)
        scores[:, :, :-1].masked_fill_(sentence.empty[:, None], -1e4)
        scores[:, :, :WIDE] = -1e4  # and no sign comes from no word
        for one, picks in enumerate(picked.tolist()):
            said = {(pick - 1) // WIDE for pick in picks if pick}
            scores[one, -1, next((place for place in self.WANTED if place not in said), end) * WIDE] = 0.0
        return scores


def test_a_negation_stays_with_the_words_it_denies(translator):
    """VOCÊ TER MÉDICO NÃO_TER FEBRE and NÃO_TER VOCÊ TER MÉDICO FEBRE leave it open what there is not."""
    from translate import INSISTENCE, Translator

    backwards = Translator(LastPartFirst(skipped=0), translator.vocabulary, translator.candidates, translator.words, {})

    words = tokens("não tem febre, você tem médico")
    assert not backwards._search([words], 3, 0.0)[0][0].complete, "it starts at the end, and then it is too late"
    for one in backwards._search([words], 3, INSISTENCE)[0]:
        in_the_second = [pick.place > words.index(",") for pick in one.picks]
        assert one.complete and in_the_second == sorted(in_the_second), one.names


def test_names_shown_are_the_closest_to_the_word_that_was_written(translator):
    pytest.importorskip("onnxruntime")
    from export_translation import Lexicon

    lexicon = Lexicon(translator, ["MÉDICO", "DOUTOR", "NÃO_TER"])
    assert [lexicon.name(MOVEMENTS["MÉDICO"], word) for word in ("médico", "doutores", "clínico")] == ["MÉDICO", "DOUTOR", "MÉDICO"]
    assert lexicon.name(MOVEMENTS["NÃO_TER"], "não tenho") == "NÃO_TER"
    assert lexicon.name(MOVEMENTS["MÉDICO"], "doutor #") == "DOUTOR", "one of the words of the expression"


def test_a_name_far_from_the_words_is_the_one_written_in_the_lists(tables, tmp_path):
    pytest.importorskip("onnxruntime")
    from candidates import read_expressions
    from export_translation import Lexicon

    path = tmp_path / "expressions.txt"
    path.write_text("clínico geral / quem opera | DOUTOR\n", encoding="utf-8")
    lists = with_senses(tables, tmp_path, "(o) cirurgião (geral,de) | DOUTOR\n")
    lists.expressions = read_expressions(MOVEMENTS, path)
    known = collections.namedtuple("Known", "candidates vocabulary accents droppable")(lists, None, None, set())
    lexicon = Lexicon(known, ["MÉDICO", "DOUTOR"])
    names = [lexicon.name(MOVEMENTS["MÉDICO"], words) for words in ("clínico geral", "cirurgião", "geral", "médico geral")]
    assert names == ["DOUTOR", "DOUTOR", "MÉDICO", "MÉDICO"]
    assert Lexicon(known, ["MÉDICO"]).name(MOVEMENTS["MÉDICO"], "cirurgião") == "MÉDICO", "the avatar has no DOUTOR"


def test_the_server_gets_where_a_sense_is_and_which_words_are_signed_apart(translator):
    pytest.importorskip("onnxruntime")
    from export_translation import Lexicon, traits
    from senses import Sense

    lexicon = Lexicon(translator, list(SIGNS))
    run, sense = ("não", "acordo", "cedo", "hoje"), Sense(1, 2, MOVEMENTS["ACORDAR"], "ACORDAR")
    assert lexicon.place(MOVEMENTS["VOCÊ"], "você") == 0
    assert lexicon._senses(run, [sense]) == bytes([1, 0, 1 << 4 | 2])
    assert lexicon._chances("suco de laranja", [(MOVEMENTS["VOCÊ"], 1.0, 0b101)]) == bytes([0, 0, 255, 0b101])
    assert [name for name in SIGNS if traits(name) & 64] == ["NÃO_TER"]


def test_verbs_are_shown_in_the_infinitive():
    pytest.importorskip("onnxruntime")
    from export_translation import _forms

    assert _forms("quero") == ["QUERER", "QUERO"]
    assert _forms("bancos") == ["BANCOS", "BANCO"]
    assert _forms("bom dia") == ["BOM_DIA", "BOM", "DIA"]
    assert _forms("") == [], "of a sign that no word gave"


def test_a_new_round_keeps_what_was_learned_about_each_word_and_sign():
    torch = pytest.importorskip("torch")
    from dataset import RARE_SIGN, Vocabulary
    from train_translation import carry_over

    before = {"names": {10: "MÉDICO", 11: "FEBRE"}, "vocabulary": Vocabulary({"médico": 1, "febre": 2}, {10: 3, 11: 4})}
    now = {"names": {7: "FEBRE", 8: "DOR"}, "vocabulary": Vocabulary({"febre": 1, "dor": 2}, {7: 3, 8: 4})}
    weights = {"word.weight": torch.arange(3.0)[:, None], "sign.weight": torch.arange(5.0)[:, None], "end": torch.ones(2)}
    moved = carry_over(weights, before, now)
    assert moved["word.weight"].flatten().tolist() == [0, 2, 0]
    assert moved["sign.weight"].flatten().tolist() == [0, 1, 2, 4, RARE_SIGN]
    assert moved["end"] is weights["end"]


def test_the_exported_files_score_like_the_network(translator, tmp_path):
    np = pytest.importorskip("numpy")
    torch = pytest.importorskip("torch")
    pytest.importorskip("onnx")
    runtime = pytest.importorskip("onnxruntime")
    from candidates import SLOTS as WIDE
    from export_translation import FROM_READER, export_network

    net, words = translator.net, tokens("Você não tem febre hoje?")
    inputs = translator._inputs([words], [translator.rows(words)])
    export_network(net, tmp_path, {"version": "test"})
    reader, picker = (runtime.InferenceSession(str(tmp_path / name)) for name in ("reader.onnx", "picker.onnx"))
    names = ("words", "letters", "shapes", "signs", "features")
    read = reader.run(None, {name: value.numpy() for name, value in zip(names, inputs)})
    open_slots = np.flatnonzero(~read[FROM_READER.index("empty")][0])
    picks = open_slots[:: len(open_slots) // 4][:4]
    with torch.no_grad():
        whole = net.decode(net.encode(*inputs), torch.tensor([[0, *(picks + 1)]]), inputs[-1])[0].numpy()

    sizes = net.sizes
    past = np.zeros((2 * sizes["pickers"], 1, sizes["heads"], 0, sizes["size"] // sizes["heads"]), np.float32)
    last, times = np.zeros(1, np.int64), np.zeros((1, len(words) + 1), np.int64)
    for step, picked in enumerate([0, *(picks + 1)]):
        if step:
            place = (picked - 1) // WIDE
            times[0, place] += 1
            last[0] = place or last[0]
        now = {"picked": np.array([picked]), "last": last, "times": times, "source": np.zeros(1, np.int64), "past": past}
        scores, past = picker.run(None, dict(zip(FROM_READER, read)) | now)
        assert np.abs(scores[0] - whole[step]).max() < 0.1
