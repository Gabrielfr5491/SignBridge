from __future__ import annotations

import sys
from pathlib import Path

import numpy as np
import pytest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

from count_sign_pairs import SERVICE_SHARE, count, sentences, service_signs, signs_of
from evaluate_sign_matcher import Context, Tally, chances
from libras_vocabulary import avatar_signs, one_name

SIGNS = ["EU", "QUERER", "ÁGUA", "BANCO"]
# The sentences behind the counts of LibrasSignContextTests.cs.
CORPUS = [("EU", "QUERER", "ÁGUA")] * 3 + [("EU", "QUERER", "BANCO"), ("BANCO",)] + [("QUERER", "NAVE")]


def test_counts_what_follows_each_sign():
    counts = count(CORPUS[:5], SIGNS)
    assert counts["times"] == [4, 4, 3, 2, 5]
    assert counts["totals"] == [4, 4, 3, 2, 5] and counts["kinds"] == [1, 2, 1, 1, 2]
    eu, edge = counts["starts"][0:2], counts["starts"][4:6]
    assert counts["next"][slice(*eu)] == [1] and counts["pairs"][slice(*eu)] == [4]
    assert counts["next"][slice(*edge)] == [0, 3] and counts["pairs"][slice(*edge)] == [4, 1]


def test_a_sign_outside_the_list_is_only_counted():
    counts = count(CORPUS, SIGNS)
    assert counts["totals"][1] == 5 and counts["kinds"][1] == 3
    assert max(counts["next"]) == len(SIGNS)


def test_half_of_the_weight_goes_to_customer_service():
    counts = count(CORPUS * 100, SIGNS, frozenset({"BANCO"}))
    plain = count(CORPUS * 100, SIGNS)
    assert sum(counts["times"][:4]) * (1 - SERVICE_SHARE) == pytest.approx(sum(plain["times"][:4]))
    assert counts["times"][3] > plain["times"][3] and counts["times"][:3] == plain["times"][:3]
    assert counts["pairs"][counts["starts"][4] + 2] > plain["pairs"][plain["starts"][4] + 2]  # the first of a sentence
    listed = {one_name(sign) for sign in avatar_signs().values()}
    assert {"PIX", "BANCO"} <= service_signs() and len(service_signs() & listed) > 300


@pytest.mark.parametrize(("token", "signs"), [
    ("1S_COMPRAR_3S", ["COMPRAR"]), ("CASA&LUGAR", ["CASA"]), ("NÃO_XYZW", ["NÃO", "XYZW"]), ("123,45", [""]),
])
def test_names_of_the_corpus_become_names_of_the_list(token, signs):
    assert signs_of(token) == [one_name(avatar_signs().get(sign, sign)) for sign in signs]


def test_reads_each_sentence_once(tmp_path):
    corpus = tmp_path / "gloss.csv"
    corpus.write_text("id,libras-gloss\n1,EU EU CASA [PONTO]\n2,EU CASA [PONTO]\n3,[PONTO]\n", encoding="utf-8")
    assert sentences(corpus) == [("EU", "CASA")]


def test_what_may_follow_a_sign_adds_up_to_one():
    context = Context(CORPUS[:5], SIGNS, frozenset())
    for sign in (None, 0, 1, 2, 3):
        assert np.exp(context.after(sign)).sum() == pytest.approx(1)
    after, before = np.exp(context.after(1)), np.exp(context.before(2))
    assert after[2] > after[3] > after[0]
    assert before[1] == pytest.approx(after[2])


def test_the_signs_around_choose_between_two_that_look_alike():
    context = Context(CORPUS * 20, SIGNS, frozenset())
    looks = [np.array([1, 0, 0, 0.0]), np.array([0, 1, 0, 0.0]), np.array([0, 0, 0.8, 0.82])]
    assert chances(looks[2:], context, 20)[0].argmax() == 3
    found = chances(looks, context, 20)
    assert [row.argmax() for row in found] == [0, 1, 2]
    assert all(row.sum() == pytest.approx(1) for row in found)
    assert chances(looks, context, 20, {2: 3})[2].tolist() == [0, 0, 0, 1]  # the person said so


def test_every_sign_weighs_the_same():
    tally, trusted = Tally(), np.array([True, False])
    for _ in range(9):
        tally.add(np.array([0.99, 0.01]), trusted, 0)
    tally.add(np.array([0.99, 0.01]), trusted, 1)
    assert str(tally).split(" | ") == ["2", "50%", "100%", "100%"] + ["50.0% / 50.0%"] * 4


def test_a_sign_that_few_people_were_recorded_making_is_always_asked():
    tally = Tally()
    tally.add(np.array([0.01, 0.99]), np.array([True, False]), 1)
    assert str(tally).split(" | ") == ["1", "100%", "100%", "100%"] + ["0.0% / 0.0%"] * 4
