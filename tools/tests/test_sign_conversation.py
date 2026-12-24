from __future__ import annotations

import sys
from dataclasses import replace
from pathlib import Path

import numpy as np
import pytest
import torch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))

import evaluate_sign_matcher
from count_sign_pairs import SERVICE_SHARE, count, sentences, service_signs, signs_of
from cut_sentence_signs import Sentence
from evaluate_sign_matcher import (
    Context, Takes, Tally, by_fold, chances, closest, piece_at, report_spoken, spoken, trusted,
)
from libras_vocabulary import avatar_signs, one_name
from sign_matcher import SignEncoder
from train_sign_matcher import Examples, restore, save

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


def listed() -> Examples:
    """The avatar makes all four signs. ANA and BIA were recorded making ÁGUA, and ANA also said BANCO in a sentence."""
    shown = [("EU", "", False), ("QUERER", "", False), ("ÁGUA", "", False), ("BANCO", "", False),
             ("ÁGUA", "ANA", False), ("ÁGUA", "BIA", False), ("BANCO", "ANA", True)]
    signs, people, in_sentences = zip(*shown)
    return Examples(SIGNS, np.array([SIGNS.index(sign) for sign in signs]), torch.eye(len(shown)), np.array(people),
                    np.array(in_sentences))


def test_a_sign_is_as_close_as_its_closest_example():
    seen = np.array([[0, 0.1, 0.2, 0, 0.7, 0, 0.5]], np.float32)
    everything = np.full(7, True)
    assert closest(seen, listed(), everything)[0] == pytest.approx([0, 0.1, 0.7, 0.5])
    assert closest(seen, listed(), listed().person == "")[0] == pytest.approx([0, 0.1, 0.2, 0])
    assert trusted(listed(), everything).tolist() == [False, False, True, False]
    assert not trusted(listed(), listed().person != "BIA").any(), "one person is not enough"
    assert not trusted(replace(listed(), in_sentences=listed().person != ""), everything).any(), "only made in sentences"


def test_nobody_is_compared_with_their_own_recordings():
    seen = np.array([[0, 0, 0.2, 0, 0.7, 0.4, 0.5]], np.float32)
    takes = Takes(listed(), np.array([2]), np.array(["ANA"]), np.array(["minds"]), seen, 0)
    assert takes.new[0][0] == pytest.approx([0, 0, 0.2, 0])
    assert takes.look(0, listed().sign == 2)[0] == pytest.approx([0, 0, 0.4, 0])


def test_a_sign_is_found_where_most_of_it_was_cut():
    found = [(0, 9), (10, 39), (40, 49)]
    assert piece_at((1, 11), found) == 0
    assert piece_at((10, 24), found) == 1  # half of it
    assert piece_at((10, 19), found) is None  # it was cut together with others
    assert piece_at((60, 70), found) is None


def test_a_sign_that_was_not_found_is_an_error():
    tally = Tally()
    tally.miss(0)
    tally.add(np.array([0.01, 0.99]), np.array([True, True]), 1)
    assert str(tally).split(" | ") == ["2", "50%", "50%", "50%"] + ["50.0% / 0.0%"] * 4


def test_reads_a_sentence_without_the_examples_of_who_made_it(monkeypatch, capsys):
    frames = np.zeros((40, 162), np.float32)
    frames[5:15], frames[20:30] = 2, 6  # as the examples of the avatar for ÁGUA, and of ANA for BANCO
    monkeypatch.setattr(evaluate_sign_matcher, "cuts", lambda _, frames: [(5, 14), (20, 29)])
    like = np.eye(8, 7, dtype=np.float32)  # the last one is like nothing
    monkeypatch.setattr(evaluate_sign_matcher, "seen_as", lambda _, signs: np.stack(
        [like[int(sign.max()) if len(np.unique(sign)) == 2 else 7] for sign in signs]))
    signs = [("ÁGUA", (5, 14)), ("BANCO", (20, 29)), ("SUMIR", (30, 31)), ("EU", (32, 39))]
    by = {person: spoken(Sentence("Água do banco", person, frames, signs, True), listed(), listed().sign >= 0, [], None)
          for person in ("ANA", "BIA")}
    assert by["BIA"].signs == [2, 3, 0] and by["BIA"].piece == [0, 1, None], "SUMIR is not in the list"
    assert by["BIA"].looks[1][0].argmax() == 3
    assert not by["ANA"].looks[1][0].any()
    report_spoken([by["ANA"]], [by["BIA"]], Context(CORPUS, SIGNS, frozenset()), 20)
    printed = capsys.readouterr().out
    assert "Signs of the list in them: 3; found as one sign: 67%" in printed
    assert "examples from other sentences too | 3 | 67% | 67% | 67% |" in printed


def test_what_learned_from_everything_is_not_tested(tmp_path):
    for name, fold in (("a", 1), ("b", 0), ("all", None)):
        save(SignEncoder(width=16, size=8, layers=1, parts=2, part_size=4), tmp_path / name, fold)
    assert list(by_fold([tmp_path / "a", tmp_path / "b"], restore)) == [0, 1]
    with pytest.raises(ValueError, match="learned from everything"):
        by_fold([tmp_path / "a", tmp_path / "all"], restore)
