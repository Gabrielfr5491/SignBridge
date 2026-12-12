import numpy as np
import pytest

pytest.importorskip("cv2")

from evaluate_camera_conditions import cohort_report, transform_frame


def test_resolution_and_darkening_preserve_shape_and_source():
    source = np.full((480, 640, 3), 160, dtype=np.uint8)
    small = transform_frame(source, "low_resolution")
    dim = transform_frame(source, "low_resolution_dim")
    assert small.shape == dim.shape == (270, 360, 3)
    assert (small == 160).all()
    assert (dim == 80).all()
    assert (source == 160).all()


def test_off_center_crop_removes_left_edge_without_mirroring():
    source = np.broadcast_to(np.arange(100, dtype=np.uint8)[None, :, None], (30, 100, 3)).copy()
    crop = transform_frame(source, "side_cropped")
    assert crop[0, 0, 0] == 22
    assert crop[0, -1, 0] == 95
    with pytest.raises(ValueError):
        transform_frame(source, "inverted")


def test_no_tracking_result_is_counted_separately_from_model_predictions():
    assert cohort_report([None, None], {}) == {
        "clips": 2, "tracking_failed": 2, "models": {},
    }
