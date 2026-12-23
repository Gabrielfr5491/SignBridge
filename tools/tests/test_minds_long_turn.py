import unittest
import numpy as np
from train_minds_long_turn import make_turns, order_bucket, evaluate
from assess_minds_long_review import longest_blank_run, review, select

class LongTurnTests(unittest.TestCase):
    def setUp(self):
        self.rows=[(np.full((48,150),i,dtype=np.float32),i,p)
                   for i in (1,2,3,-1) for p in (1,2) for _ in range(2)]
    def test_long_turn_split_and_unknown_controls(self):
        train=make_turns(self.rows,20,'train',1,[1,2,3],[-1])
        valid=make_turns(self.rows,20,'validation',2,[1,2,3],[-1],True)
        self.assertFalse(any(k in ('unknown_real','mixed_unknown') for _,_,_,k in train))
        self.assertTrue(any(k=='mixed_unknown' for _,_,_,k in valid))
        for _,y,_,k in train:
            if k=='composed':self.assertIn(order_bucket(y),range(6))
        for _,y,_,k in valid:
            if k=='composed':
                self.assertGreaterEqual(len(y),5);self.assertLessEqual(len(y),12)
                self.assertIn(order_bucket(y),range(6,8))
    def test_metrics_distinguish_mixed_from_pure_unknown(self):
        records=[('composed',[1,2],np.array([1,1,2,2]),np.ones(4)),
                 ('mixed_unknown',[1],np.array([1,1]),np.ones(2)),
                 ('unknown_real',[],np.array([1,1]),np.ones(2)),
                 ('frozen',[],np.zeros(2,dtype=int),np.ones(2))]
        m=evaluate(records)
        self.assertEqual(m['exact'],1);self.assertEqual(m['mixed_unknown_emits'],1)
        self.assertEqual(m['unknown_real_false'],1);self.assertEqual(m['frozen_false'],0)
    def test_gate_requires_whole_turn_agreement(self):
        records=[('composed',[1],[1],False,.99,1),
                 ('mixed_unknown',[1],[1],True,.99,1),
                 ('unknown_real',[],[1],True,.99,1)]
        m=review(records,0.,10,True)
        self.assertEqual(m['accepted'],0);self.assertEqual(m['mixed_accepted'],1)
        self.assertIsNone(select(records))
    def test_blank_run(self):
        self.assertEqual(longest_blank_run([0,0,1,0,0,0,2,0]),3)
if __name__=='__main__':unittest.main()
