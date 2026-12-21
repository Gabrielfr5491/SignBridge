"""Mechanical safeguards; these synthetic cases do not measure Libras accuracy."""
import unittest

import numpy as np
import torch

from assess_libras_facial_cues import temporal
from train_minds_landmarks import POSE, POSE_SIZE, HAND_SIZE, FEATURES, frame_features
from train_minds_robust import augment, MotionClassifier

try:
    from train_text_gloss_copy import CopyTranslator
except ImportError:
    CopyTranslator = None


class ResearchModelsTest(unittest.TestCase):
    @unittest.skipIf(CopyTranslator is None, "optional sentencepiece dependency")
    def test_copy_probabilities_are_finite_and_normalized(self):
        m = CopyTranslator(16)
        src = torch.tensor([[1, 4, 6, 2, 0], [1, 7, 2, 0, 0]])
        target = torch.tensor([[1, 6, 7], [1, 7, 0]])
        logprobs = m(src, target)
        self.assertEqual(tuple(logprobs.shape), (2, 3, 16))
        self.assertTrue(torch.isfinite(logprobs).all().item())
        self.assertTrue(torch.allclose(logprobs.exp().sum(-1), torch.ones(2, 3), atol=1e-6))
        (-logprobs[:, :, 6].mean()).backward()
        self.assertTrue(torch.isfinite(m.gate.weight.grad).all().item())

    def test_geometry_respects_missing_hand(self):
        pose = np.full((len(POSE), 2), .5, dtype=np.float32)
        pose[1] = (.6, .5); pose[2] = (.4, .5)
        pose[5] = (.6, .6); pose[6] = (.4, .6)
        hands = np.full((2, 21, 3), np.nan, dtype=np.float32)
        hands[0] = np.array([[.6, .6 + .003*i, 0.] for i in range(21)])
        features = frame_features(pose, hands)
        self.assertEqual(len(features), FEATURES)
        self.assertEqual(features[POSE_SIZE], 1)
        self.assertEqual(features[POSE_SIZE + HAND_SIZE], 0)
        self.assertTrue(np.isfinite(features).all())

    def test_temporal_causality(self):
        x = np.arange(15, dtype=np.float32).reshape(5, 3)
        y = x.copy(); y[3:] = -999
        self.assertTrue(np.array_equal(temporal(x)[:3], temporal(y)[:3]))

    def test_augmentation_never_invents_missing_hands(self):
        x = torch.zeros(2, 48, FEATURES)
        y = augment(x)
        self.assertTrue(torch.count_nonzero(y[:,:,POSE_SIZE:]).item() == 0)
        self.assertTrue(torch.count_nonzero(x).item() == 0)
        self.assertTrue(torch.isfinite(MotionClassifier(20)(y)).all().item())

if __name__=="__main__":unittest.main()
