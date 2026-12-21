import sys,unittest
from pathlib import Path
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
from assess_minds_temporal_review import segment_decode
class ReviewTests(unittest.TestCase):
    def test_short_gap(self):
        self.assertEqual(segment_decode([1,0,1],[1,1,1],bridge=1),[1])
    def test_long_gap_preserves_repeat(self):
        self.assertEqual(segment_decode([1,0,0,1],[1]*4,bridge=1),[1,1])
    def test_other_sign_not_merged(self):
        self.assertEqual(segment_decode([1,2,1],[1]*3,bridge=4),[1,2,1])
    def test_confidence_and_short_noise(self):
        self.assertEqual(segment_decode([1,1,2,3],[.99,.99,.4,.99],min_frames=2),[1])
if __name__=='__main__':unittest.main()
