import sys
import unittest
from pathlib import Path

import numpy as np

sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from train_minds_segmental_open_set_v2 import (
    FEATURES, windows, descriptor, decode_from_scores, summarize, decode,
    train_window_rows, make_turns, OUTLIER_NAMES, VAL_UNKNOWN_NAMES, TEST_UNKNOWN_NAMES,
)

def fake_motion(frames=24):
    x=np.zeros((frames,FEATURES),dtype=np.float32)
    x[:,0]=np.arange(frames,dtype=np.float32)*.1
    return x

class TestWindowDecoder(unittest.TestCase):
    def test_no_oracle_and_repeated_signs_stay_separate(self):
        x=fake_motion()
        grid,edges=windows(len(x))
        labels=np.ones(len(edges),dtype=int)
        probs=np.full(len(edges),.10)
        for k,(_,_,a,b) in enumerate(edges):
            if (a,b) in ((0,12),(12,24)):probs[k]=.99
        seq=decode_from_scores(x,grid,edges,labels,probs,np.ones(len(edges)))
        self.assertEqual([(s[0],s[3],s[4]) for s in seq],[(1,0,12),(1,12,24)])

    def test_unknown_interval_withholds_whole_turn(self):
        seq=[(1,.99,.3,0,12),(0,.99,np.inf,12,24),(2,.99,.4,24,36)]
        s=summarize([("mixed",[1,2],seq)],.5,1.)
        self.assertEqual(s["mixed_accepted"],0)
        self.assertEqual(s["mixed_any_known"],1)

    def test_low_confidence_and_distance_zero_offer(self):
        s=summarize([("known",[1],[(1,.99,2.,0,12)]),
                     ("known",[1],[(1,.30,.2,0,12)])],.5,1.)
        self.assertEqual(s["accepted"],0)
        self.assertEqual(s["exact_raw"],2)

    def test_stationary_does_not_query_model_or_emit(self):
        class RefuseModel:
            def predict(self,_):
                raise AssertionError("stationary x must not be classified")
        self.assertEqual(decode(np.zeros((48,FEATURES),dtype=np.float32),RefuseModel()),[])

    def test_descriptor_finite(self):
        self.assertTrue(np.isfinite(descriptor(fake_motion())).all())

    def test_unknown_classes_are_disjoint(self):
        self.assertFalse(OUTLIER_NAMES&VAL_UNKNOWN_NAMES)
        self.assertFalse(OUTLIER_NAMES&TEST_UNKNOWN_NAMES)
        self.assertFalse(VAL_UNKNOWN_NAMES&TEST_UNKNOWN_NAMES)

    def test_real_outlier_exposure_excludes_other_classes(self):
        fake=[(fake_motion(48),1,1),(fake_motion(48),2,2),
              (fake_motion(48),3,1),(fake_motion(48),4,2)]
        _,y,*_=train_window_rows(fake,[1],[2],1,True)
        self.assertEqual(set(y),{0,1})
        _,y,*_=train_window_rows(fake,[1],[2],1,False)
        self.assertEqual(set(y),{1})
        self.assertEqual(len(y),4)

    def test_validation_test_mixed_labels_and_no_person_cross(self):
        fake=[]
        for c in (1,2,3):
            for p in (1,2):
                fake.append((fake_motion(48)+p*100,c,p))
        turns=make_turns(fake,[1,2],[3],9,1,"test")
        for x,l,kind,p in turns:
            # All frames originate with same person, including composed pauses.
            self.assertTrue(np.all(x[:,1]==p*100))
            if kind in ("known","mixed"):self.assertTrue(set(l)<={1,2})

if __name__=="__main__":unittest.main()
