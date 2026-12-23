import sys
import unittest
from pathlib import Path
import numpy as np
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from train_minds_segmental_open_set_v2 import FEATURES,POSE_SIZE,HAND_SIZE
from assess_minds_hand_visibility_shift import reflect_and_swap,drop_auxiliary_hand,dominant_only

class HandVisibilityTest(unittest.TestCase):
    def test_reflection_involution_and_no_mutation(self):
        x=np.random.default_rng(55).normal(size=(3,FEATURES)).astype(np.float32)
        before=x.copy()
        self.assertTrue(np.array_equal(reflect_and_swap(reflect_and_swap(x)),x))
        self.assertTrue(np.array_equal(x,before))

    def test_ablation_zeroes_auxiliary_hand_only(self):
        x=np.ones((3,FEATURES),dtype=np.float32)
        z=drop_auxiliary_hand(x,0)
        self.assertTrue(np.all(x==1.))
        self.assertTrue(np.all(z[:,POSE_SIZE:POSE_SIZE+HAND_SIZE]==0.))
        self.assertTrue(np.all(z[:,:POSE_SIZE]==1.))
        self.assertTrue(np.all(z[:,POSE_SIZE+HAND_SIZE:]==1.))

    def test_dominant_motion_canonicalized_to_right(self):
        x=np.zeros((12,FEATURES),dtype=np.float32)
        x[:,POSE_SIZE]=1.
        x[:,POSE_SIZE+1]=np.arange(12,dtype=np.float32)
        z=dominant_only(x)
        self.assertTrue(np.all(z[:,POSE_SIZE:POSE_SIZE+HAND_SIZE]==0.))
        self.assertTrue(np.all(z[:,POSE_SIZE+HAND_SIZE]==1.))
        self.assertTrue(np.all(z[:,POSE_SIZE+HAND_SIZE+1]==-np.arange(12)))
if __name__=="__main__":unittest.main()
