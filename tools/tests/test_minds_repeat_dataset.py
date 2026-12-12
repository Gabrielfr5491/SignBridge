import numpy as np
import pytest

from evaluate_repeat_confidence import best_softmax, idle_probes, summarize
from minds_repeat_dataset import assignment


def test_repeat_assignment_holds_out_people_and_uses_new_test_recordings():
    old, additional = assignment()
    training = [key for key in old + additional if int(key[0][-2:]) <= 7]
    validation = [key for key in old + additional if key[0] in {"minds-08", "minds-09"}]
    test = [key for key in old + additional if int(key[0][-2:]) >= 10]
    assert [len(part) for part in (training, validation, test)] == [140, 20, 30]
    person_sets = [{person for person, _, _ in part} for part in (training, validation, test)]
    assert len(set.union(*person_sets)) == sum(map(len, person_sets)) == 12
    assert all(number == "02" for _, _, number in test)
    assert all(number == "01" for _, _, number in validation)


def test_confidence_is_stable_and_counts_rejections_separately():
    logits = np.array([[1001.0, 1000.0], [0.0, 0.0], [-4.0, 4.0]])
    assert summarize(logits, np.array([0, 1, 0])) == {
        "correct_top1": 1,
        "correct_accepted": 1,
        "incorrect_accepted": 1,
        "rejected": 1,
        "accepted_marked_partial": 0,
    }
    with pytest.raises(ValueError):
        best_softmax(np.array([[float("nan")]]))


def test_idle_probes_are_static_and_do_not_modify_input():
    real = np.arange(2 * 30 * 162).reshape(2, 30, 162)
    probes = idle_probes(real)
    for window in probes.values():
        np.testing.assert_array_equal(window[:, 0, :], window[:, -1, :])
    assert (probes["pose_only_static"][:, :, 36:] == 0).all()
    assert (real[:, :, 36:] != 0).all()


def test_tempo_warps_training_only_and_preserves_window_endpoints():
    import pandas as pd
    from augment_sign_tempo import tempo_warp, with_tempo

    linear = np.arange(30 * 162, dtype=np.float32).reshape(30, 162)
    slow = tempo_warp(linear, 1.35)
    np.testing.assert_allclose(slow[0], linear[0])
    np.testing.assert_allclose(slow[-1], linear[-1])
    assert (np.diff(slow[:, 0]) > 0).all()
    assert not np.allclose(slow[15], linear[15])
    original = pd.DataFrame([
        {"split": split, "sample_id": split, "features": linear.ravel().tolist(), "is_augmented": False}
        for split in ("train", "val", "test")
    ])
    augmented = with_tempo(original)
    assert augmented[augmented["is_augmented"]]["split"].tolist() == ["train", "train"]
    pd.testing.assert_frame_equal(augmented.iloc[:3], original)


def test_sixteen_sign_candidate_extends_existing_label_order_without_production_aliases():
    from minds_added_signs import COHORTS
    from minds_repeat_dataset import SIGNERS
    from mvp_catalog import MVP_CONCEPT_IDS
    from train_minds_expanded import EXPECTED_COUNTS, VOCABULARIES

    previous, expanded = VOCABULARIES["12"], VOCABULARIES["16"]
    new = tuple(COHORTS["16"].values())
    assert expanded == previous + new
    assert len(set(expanded)) == 16
    assert not set(new).intersection(MVP_CONCEPT_IDS)
    assert len(SIGNERS) * len(new) == 48
    assert EXPECTED_COUNTS["16"] == {
        split: count + len(new) * n_signers
        for (split, count), n_signers in zip(EXPECTED_COUNTS["12"].items(), (7, 2, 3), strict=True)
    }


def test_shared_comparison_keeps_old_classes_and_refuses_reordered_manifests():
    import pandas as pd

    from evaluate_repeat_confidence import shared_label_rows

    clips = pd.DataFrame({"class_index": [0, 2, 1, 0]})
    assert shared_label_rows(clips, ["A", "B", "C"], ["A", "B"]).index.tolist() == [0, 2, 3]
    with pytest.raises(ValueError, match="order"):
        shared_label_rows(clips, ["A", "B", "C"], ["B", "A"])


def test_focus_uses_new_repetitions_from_separate_people():
    from train_minds_focus import TARGETS, assignment
    from train_minds_expanded import VOCABULARIES

    assert set(TARGETS.values()) <= set(VOCABULARIES["16"])
    assert all(assignment(signer, "cinco") == 3 for signer in range(1, 8))
    assert all(assignment(signer, "filho") == 2 for signer in range(1, 8))
    assert all(assignment(signer, gloss) is None for signer in (8, 9) for gloss in TARGETS)
    assert all(assignment(signer, "cinco") == 4 for signer in (10, 11, 12))
    assert all(assignment(signer, "filho") == 3 for signer in (10, 11, 12))


def test_disagreement_and_weak_confidence_are_rejected_not_counted_as_correct():
    from evaluate_minds_candidates import summarize_agreement

    first = np.array([[5., 0.], [5., 0.], [5., 0.], [0., 5.]])
    second = np.array([[5., 0.], [0., 5.], [0.1, 0.], [0., 5.]])
    assert summarize_agreement(first, second, np.array([0, 0, 0, 0])) == {
        "correct_accepted": 1, "incorrect_accepted": 1, "rejected": 2, "disagreed": 1,
    }
