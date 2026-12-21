import sys,unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
import numpy as np
from assess_minds_prefix_beam import PrefixBeam
class PrefixTests(unittest.TestCase):
    def test_repeats(self):
        rows=np.log(np.array([[.01,.98,.01],[.98,.01,.01],[.01,.98,.01]]))
        self.assertEqual(PrefixBeam().push(rows)[0],[1,1])
    def test_no_blank_no_repeat(self):
        rows=np.log(np.array([[.01,.98,.01],[.01,.98,.01]]))
        self.assertEqual(PrefixBeam().push(rows)[0],[1])
    def test_chunk_equivalence_and_reset(self):
        rows=np.log(np.array([[.01,.98,.01],[.98,.01,.01],[.01,.01,.98],[.98,.01,.01]]))
        whole=PrefixBeam().push(rows)
        decoder=PrefixBeam();decoder.push(rows[:2]);self.assertEqual(decoder.push(rows[2:]),whole)
        decoder.reset();self.assertEqual(decoder.push(rows[2:])[0],[2])
    def test_blank(self):
        self.assertEqual(PrefixBeam().push(np.log(np.array([[.99,.005,.005]]*3)))[0],[])
if __name__=='__main__':unittest.main()
