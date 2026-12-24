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


def fixture(name: str) -> list[list[str]]:
    return [line.split("\t") for line in (FIXTURES / name).read_text(encoding="utf-8").splitlines()]


EXAMPLES = fixture("portuguese-tokens.tsv")
MOVEMENTS = Movements(
    {
        "MÉDICO": [10, 1.0], "DOUTOR": [10, 1.0], "NÃO_TER": [11, 1.0], "TER": [12, 1.0], "AJUDAR": [13, 1.0],
        "1S_AJUDAR_2S": [14, 1.0], "FEBRE": [15, 1.0], "VOCÊ": [16, 1.0], "TCHAU": [17, 1.0], "LOGO": [18, 1.0],
        "ATÉ": [19, 1.0], "HOJE": [20, 1.0], "EU": [21, 1.0], "BOM": [22, 1.0], "NÃO_BOM": [23, 1.0], "ONDE": [24, 1.0],
        "DE_NADA": [25, 1.0], "NADA": [26, 1.0],
    }
)  # fmt: skip
TALKS = [
    ("você tem febre", "VOCÊ TER FEBRE"), ("não tem médico", "NÃO_TER MÉDICO"), ("eu tenho febre", "EU TER FEBRE"),
    ("hoje não tem médico", "HOJE NÃO_TER MÉDICO"), ("não tem hoje", "NÃO_TER HOJE"), ("você tem médico", "VOCÊ TER MÉDICO"),
    ("até logo", "TCHAU"), ("até hoje", "ATÉ HOJE"), ("eu tenho médico", "EU TER MÉDICO"),
    ("não tem febre", "NÃO_TER FEBRE"), ("até logo", "TCHAU"), ("até logo", "TCHAU"),
]  # fmt: skip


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


def signs(text: str) -> list[int]:
    return [MOVEMENTS[name] for name in text.split()]


@pytest.fixture(scope="module")
def tables():
    pytest.importorskip("simplemma")
    from candidates import learn_tables

    return learn_tables([(text.split(), signs(translation)) for text, translation in TALKS])


@pytest.fixture(scope="module")
def candidates(tables):
    from candidates import Candidates, Dictionary

    return Candidates(tables, Dictionary(MOVEMENTS, tables.uses, {}), {("dona",): signs("VOCÊ")})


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

    fewer = Candidates(tables, Dictionary(MOVEMENTS, tables.uses, {}), {("dona",): signs("VOCÊ")}, set(signs("FEBRE TER")))
    assert set().union(*found(fewer, "dona você não tem febre até logo de nada")) == set(signs("FEBRE TER"))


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


@pytest.mark.parametrize(("text", "denied", "asked"), fixture("libras-musts.tsv"))
def test_denials_and_questions_are_the_ones_the_server_finds(text, denied, asked):
    pytest.importorskip("simplemma")
    from musts import denials, question_at

    words = [token.lower() for token in tokens(text)]
    assert " ".join(f"{at}:{first}-{end}" for at, first, end in denials(words)) == denied
    assert " ".join(map(str, question_at(words))) == asked


def said(candidates, sentence: str) -> list[set[str]]:
    """The signs that can say each thing the translation has to keep."""
    from candidates import SLOTS as WIDE
    from dataset import rows_of
    from musts import musts

    words = tokens(sentence)
    options = rows_of(words, candidates.of_sentence(words), {})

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


def test_a_sentence_that_denies_nothing_gets_no_negative_sign(candidates):
    from musts import without_invented_negations

    def offered(sentence: str) -> set[str]:
        words = tokens(sentence)
        return {option.name for of_word in without_invented_negations(words, candidates.of_sentence(words)) for option in of_word}

    assert "NÃO_BOM" in offered("não é bom")
    assert "NÃO_BOM" not in offered("é bom")
    assert "BOM" in offered("é bom")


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
    return Translator(net, vocabulary, candidates, {word for text, _ in TALKS for word in text.split()})


def test_what_the_first_search_leaves_out_is_searched_for_once_more(translator):
    texts = ["Não tem médico hoje.", "Gabriela tem 39 hoje", "", "Você não tem febre, tem?"]
    first, second, nothing, last = translator(texts)
    assert first[0].complete and "NÃO_TER" in first[0].names
    assert second[0].complete and {"GABRIELA", "39"} <= set(second[0].names)
    assert last[0].complete and "NÃO_TER" in last[0].names
    assert nothing == []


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
