import sys
from pathlib import Path
import unittest

import numpy as np

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from assess_libras_causal_facials import features


class CausalFacialFeatureTests(unittest.TestCase):
    def test_future_frames_do_not_change_preceding_features(self):
        x = np.random.default_rng(42).normal(size=(150, 36)).astype(np.float32)
        modified = x.copy()
        modified[73:] += 1000
        for mode in ("raw", "hybrid", "relative"):
            self.assertTrue(np.allclose(features(x, mode)[:73], features(modified, mode)[:73]))
            self.assertTrue(np.allclose(features(x, mode)[:73], features(x[:73], mode)))

    def test_constant_recording_has_no_motion(self):
        x = np.ones((40, 36), dtype=np.float32)
        self.assertTrue(np.allclose(features(x, "relative"), 0))

    def test_single_frame_is_valid_finite_geometry(self):
        for mode in ("raw", "hybrid", "relative"):
            result = features(np.ones((1, 5), dtype=np.float32), mode)
            self.assertEqual(result.shape[0], 1)
            self.assertTrue(np.isfinite(result).all())


if __name__ == "__main__":
    unittest.main()
