import numpy as np
import pytest

from landmark_occlusion import HAND_SLICES, SCENARIOS, mask_hands, mix_training_occlusion


@pytest.mark.parametrize("scenario", SCENARIOS)
def test_missing_hands_are_seeded_contiguous_and_leave_pose_intact(scenario):
    x = np.ones((16, 30, 162), dtype=np.float32)
    masked = mask_hands(x, np.random.default_rng(12), scenario)
    np.testing.assert_array_equal(masked, mask_hands(x, np.random.default_rng(12), scenario))
    assert masked.dtype == x.dtype
    assert np.all(x == 1)
    assert np.all(masked[..., :36] == 1)
    hand_count, minimum, maximum = SCENARIOS[scenario]
    for window in masked:
        gaps = [np.flatnonzero((window[:, hand] == 0).all(axis=1)) for hand in HAND_SLICES]
        assert sum(bool(gap.size) for gap in gaps) == hand_count
        for gap in gaps:
            if gap.size:
                assert minimum <= gap.size <= maximum
                assert (np.diff(gap) == 1).all()


def test_training_mix_keeps_clean_examples_and_never_fills_missing_hands():
    x = np.ones((128, 30, 162), dtype=np.float32)
    x[:, :4, HAND_SLICES[0]] = 0
    mixed = mix_training_occlusion(x, np.random.default_rng(1))
    assert np.any((mixed == x).all(axis=(1, 2)))
    assert np.any(mixed != x)
    assert np.all(mixed[:, :4, HAND_SLICES[0]] == 0)
    assert not np.shares_memory(mixed, x)


def test_mask_rejects_incorrect_input_shape():
    with pytest.raises(ValueError, match="Expected landmarks"):
        mask_hands(np.ones((30, 162)), np.random.default_rng(1), "one-hand-gap")


def test_pose_only_negative_preserves_body_and_original_hands():
    import torch

    from train_export_onnx import pose_only_windows

    source = torch.ones((2, 30, 162))
    source[..., :36] = 0.25
    negative = pose_only_windows(source)
    torch.testing.assert_close(negative[..., :36], source[..., :36])
    assert torch.count_nonzero(negative[..., 36:]).item() == 0
    assert torch.all(source[..., 36:] == 1)


def test_uniform_negative_loss_penalizes_confident_predictions():
    import torch

    from train_export_onnx import uniform_negative_loss

    assert uniform_negative_loss(torch.tensor([[0., 0., 0.]])) < uniform_negative_loss(
        torch.tensor([[12., 0., -12.]])
    )


def test_hand_drift_changes_tracking_without_distorting_fingers_or_restoring_missing_points():
    from landmark_occlusion import drift_hands

    raw = np.random.default_rng(31).normal(size=(2, 30, 162)).astype(np.float32)
    raw[:, 3:10, 36:99] = 0
    initial = raw.copy()
    altered = drift_hands(raw, np.random.default_rng(12), 0.055)
    np.testing.assert_array_equal(raw, initial)
    np.testing.assert_array_equal(altered[..., :36], raw[..., :36])
    np.testing.assert_array_equal(altered[:, 3:10, 36:99], 0)
    assert np.any(altered[..., 99:] != raw[..., 99:])
    for hand in HAND_SLICES:
        points = raw[..., hand].reshape(2, 30, 21, 3)
        new_points = altered[..., hand].reshape(2, 30, 21, 3)
        np.testing.assert_allclose(points - points[..., :1, :], new_points - new_points[..., :1, :],
                                   atol=1e-6, rtol=1e-6)


def test_short_gap_training_never_hides_both_hands_or_a_whole_hand_window():
    source = np.ones((128, 30, 162), dtype=np.float32)
    modified = mix_training_occlusion(source, np.random.default_rng(31), short_gaps_only=True)
    holes = np.stack([(modified[..., h] == 0).all(axis=-1).sum(axis=-1) for h in HAND_SLICES], axis=1)
    assert (holes > 0).any()
    assert (holes.sum(axis=-1) == 0).any()
    assert (holes > 0).sum(axis=-1).max() == 1
    assert holes.max() <= 12


def test_single_hand_mix_keeps_clean_windows_and_tests_both_gap_lengths():
    from landmark_occlusion import mix_short_and_long_single_hand_gaps

    source = np.ones((128, 30, 162), dtype=np.float32)
    changed = mix_short_and_long_single_hand_gaps(source, np.random.default_rng(13))
    holes = np.stack([(changed[..., h] == 0).all(axis=-1).sum(axis=-1) for h in HAND_SLICES], axis=1)
    assert ((holes >= 6) & (holes <= 12)).any()
    assert (holes >= 24).any()
    assert (holes.sum(axis=-1) == 0).any()
    assert (holes > 0).sum(axis=-1).max() == 1
    assert (changed[..., :36] == 1).all()
    assert (source == 1).all()
