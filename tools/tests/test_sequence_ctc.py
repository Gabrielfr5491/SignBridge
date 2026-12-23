"""Mechanical tests; fixtures do not measure Libras accuracy."""
import sys
from pathlib import Path
import unittest
import numpy as np
import torch
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from train_minds_sequence_ctc import StreamingCTC, CausalConvCTC, SequenceDataset, IncrementalDecoder, compose, partition_order, collapse, FEATURES, POSE_SIZE, HAND_SIZE

from infer_minds_sequence_ctc import recognize

class StreamingTests(unittest.TestCase):
    def test_ctc_repeat_requires_blank(self):
        probs=torch.nn.functional.one_hot(torch.tensor([1,1,0,1,2,2,0]),3).float()
        self.assertEqual(collapse(probs),[1,1,2])
    def test_decoder_does_not_duplicate_across_chunks(self):
        p=torch.nn.functional.one_hot(torch.tensor([1,1,1,0,1,2]),3).float();d=IncrementalDecoder()
        self.assertEqual(d.push(p[:2])+d.push(p[2:]),[1,1,2]);d.reset();self.assertEqual(d.push(p[:1]),[1])
    def test_future_frames_do_not_change_prefix(self):
        model=StreamingCTC(4).eval()
        x=torch.randn(1,30,FEATURES)
        with torch.no_grad():
            torch.testing.assert_close(model(x)[:,:15],model(x[:,:15]),atol=1e-6,rtol=1e-5)
    def test_chunk_equivalence(self):
        model=StreamingCTC(4).eval();x=torch.randn(2,31,FEATURES)
        with torch.no_grad():
            a,state=model.step(x[:,:7]);b,state=model.step(x[:,7:19],state);c,state=model.step(x[:,19:],state)
            torch.testing.assert_close(torch.cat([a,b,c],dim=1),model(x),atol=1e-6,rtol=1e-5)
    def test_conv_has_no_future_leakage(self):
        model=CausalConvCTC(4).eval();x=torch.randn(1,31,FEATURES)
        with torch.no_grad():torch.testing.assert_close(model(x)[:,:15],model(x[:,:15]),atol=1e-6,rtol=1e-5)
    def test_geometry_keeps_missing_hands_absent(self):
        x=np.zeros((48,FEATURES),np.float32);ds=SequenceDataset([(x,[],np.zeros(48,np.int64),'frozen')],True,True)
        for _ in range(4):self.assertTrue(torch.count_nonzero(ds[0][0][:,POSE_SIZE:])==0)
    def test_chunked_inference_matches_batch_for_both_architectures(self):
        x=torch.randn(131,FEATURES)
        for arch,model in [('gru',StreamingCTC(4).eval()),('conv',CausalConvCTC(4).eval())]:
            with torch.no_grad():expected=collapse(model(x[None])[0].softmax(-1))
            self.assertEqual(recognize(model,x,0.,arch,11),expected)
    def test_orders_disjoint_and_heldout_classes_excluded(self):
        rows=[(np.full((48,FEATURES),y,dtype=np.float32),y,1) for y in (1,2,3,-1)]
        expected={'train':range(6),'validation':range(6,8),'test':range(8,10)}
        for i,split in enumerate(expected):
            data=compose(rows,50,split,i,[1,2,3],[-1]);
            for x,y,frame,kind in data:
                if kind=='composed':
                    self.assertIn(partition_order(y),expected[split]);self.assertTrue(all(t>0 for t in y));self.assertTrue((x>=1).all())
                elif kind=='unknown_real':self.assertNotEqual(split,'train');self.assertEqual(y,[])
if __name__=='__main__':unittest.main()
