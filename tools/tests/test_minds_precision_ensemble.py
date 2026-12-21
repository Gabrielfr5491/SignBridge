import sys
from pathlib import Path
import unittest
import numpy as np
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from train_minds_precision_ensemble import interp_hand,views,gap_control,predict_decoded
from train_minds_segmental_open_set_v2 import POSE_SIZE,HAND_SIZE,FEATURES

class PrecisionTests(unittest.TestCase):
    def test_missing_hand_is_finite(self):
        x=np.zeros((48,FEATURES),np.float32)
        v,r=views(x)
        self.assertEqual(r,[0.,0.])
        self.assertTrue(all(np.isfinite(a).all() for a in v))
    def test_short_gap_interpolates(self):
        x=np.zeros((3,HAND_SIZE),np.float32)
        x[0,0]=x[2,0]=1.
        x[2,3:]=2
        np.testing.assert_allclose(interp_hand(x)[1],1)
    def test_gap_control_preserves_left_and_pose(self):
        x=np.ones((48,FEATURES),np.float32)
        z=gap_control(x)
        np.testing.assert_equal(z[:,:POSE_SIZE+HAND_SIZE],x[:,:POSE_SIZE+HAND_SIZE])
        self.assertEqual(np.sum(z[:,POSE_SIZE+HAND_SIZE]==0),12)
        self.assertEqual(np.sum(x==0),0)
    def test_frozen_not_decoded(self):
        class Fail:
            def predict(self,x): raise AssertionError()
        self.assertEqual(predict_decoded(np.zeros((48,FEATURES)),Fail()),[])
if __name__=='__main__':unittest.main()
