"""Mechanical tests; source data is never required in CI."""
import io,pickle,sys,unittest
from pathlib import Path
import numpy as np
sys.path.insert(0,str(Path(__file__).resolve().parents[1]))
try:
    from train_ufpr_hand_research import PrimitiveUnpickler,pet_features,silhouette
except ImportError:
    PrimitiveUnpickler=None

@unittest.skipIf(PrimitiveUnpickler is None,'optional image and ML research dependencies')
class UFPRTests(unittest.TestCase):
    def test_unpickler_rejects_global(self):
        with self.assertRaises(ValueError):PrimitiveUnpickler(io.BytesIO(pickle.dumps(len))).load()
    def test_unpickler_accepts_primitive_only(self):
        d={'features':[[1.,2.,3.]],'labels':['A']};self.assertEqual(PrimitiveUnpickler(io.BytesIO(pickle.dumps(d))).load(),d)
    def test_geometry_translation_and_scale(self):
        rng=np.random.default_rng(3);p=rng.normal(size=(1,21,3)).astype(np.float32);x=np.concatenate([p.reshape(1,63),[[0.]]],axis=1);q=p*1.6+1.2;y=np.concatenate([q.reshape(1,63),[[0.]]],axis=1)
        np.testing.assert_allclose(pet_features(x,'distance'),pet_features(y,'distance'),atol=1e-6)
    def test_silhouette_respects_aspect_and_rejects_empty(self):
        from PIL import Image
        arr=np.zeros((40,80),dtype=np.uint8);arr[5:35,20:60]=255;b=io.BytesIO();Image.fromarray(arr).save(b,format='PNG');v=silhouette(b.getvalue());self.assertTrue(np.isfinite(v).all());self.assertGreater(v[-3],v[-2]);empty=io.BytesIO();Image.new('L',(40,80)).save(empty,format='PNG');
        with self.assertRaises(ValueError):silhouette(empty.getvalue())

try:
    import torch
    from train_ufpr_transfer_ctc import HandEncoder,TransferCTC,FEATURES
except ImportError:
    HandEncoder=None

@unittest.skipIf(HandEncoder is None,'optional torch/arrow research dependencies')
class TransferTests(unittest.TestCase):
    def test_transfer_encoder_frozen_and_causal(self):
        model=TransferCTC(17,HandEncoder()).eval();x=torch.randn(1,32,FEATURES)
        self.assertTrue(all(not p.requires_grad for p in model.hand.parameters()))
        with torch.no_grad():
            out=model(x);self.assertTrue(torch.isfinite(out).all());torch.testing.assert_close(out[:,:15],model(x[:,:15]),atol=1e-6,rtol=1e-5)

if __name__=='__main__':unittest.main()
