import numpy as np
import pytest
import torch
from sklearn.ensemble import ExtraTreesClassifier

from infer_continuous_libras import infer
from minds_temporal import motion_features, probabilities, temporal_decode
from train_minds_temporal import export_trees


def test_temporal_decode_preserves_repeats_and_rejects_short_blips():
    probs = np.array([[0.95, 0.05], [0.28, 0.72], [0.95, 0.05]])
    assert temporal_decode(probs, 2, 0) == []
    block = np.array([[0.05, 0.95]] * 5)
    gap = np.array([[0.95, 0.05]] * 4)
    assert temporal_decode(np.vstack([block, gap, block]), 2, 0) == [1, 1]
    assert temporal_decode(np.vstack([block, block]), 2, 0) == [1]


def test_exported_tables_match_tree_predictions_and_load_in_review(tmp_path):
    rng = np.random.default_rng(11)
    x = rng.normal(size=(30, 186)).astype(np.float32)
    f = motion_features(x)
    model = ExtraTreesClassifier(n_estimators=10, random_state=4).fit(
        f, np.arange(30) % 2
    )
    tables = export_trees(model)
    np.testing.assert_allclose(probabilities(tables, f), model.predict_proba(f))
    path = tmp_path / "model.pt"
    torch.save(
        {
            "architecture": "temporal_forest_v1",
            "features": 186,
            "glosses": ["<blank>", "A"],
            "tables": list(map(torch.from_numpy, tables)),
            "switch": 2,
            "bias": 0,
            "artificial_sequences": True,
        },
        path,
    )
    np.save(tmp_path / "x.npy", x)
    out = infer(path, [tmp_path / "x.npy"])
    assert out["artificial_sequences"]
    assert set(out["turns"][0]["glosses"]) <= {"A"}
    with pytest.raises(ValueError):
        motion_features(x[:, :162])


def test_ensemble_uses_same_turns_without_changing_prior_outputs(tmp_path):
    from minds_temporal import Ensemble
    from train_continuous_libras import ContinuousCTC

    rng = np.random.default_rng(77)
    frames = rng.normal(size=(20, 186)).astype(np.float32)
    f = motion_features(frames)
    clf = ExtraTreesClassifier(n_estimators=3, random_state=7).fit(f, np.arange(20) % 2)
    encoder = ContinuousCTC(2).eval()
    state = {
        "architecture": "temporal_forest_v1",
        "features": 186,
        "glosses": ["<blank>", "A"],
        "tables": list(map(torch.from_numpy, export_trees(clf))),
        "switch": 2,
        "bias": 0,
        "encoders": [encoder.state_dict()],
    }
    with torch.inference_mode():
        logits = encoder(torch.from_numpy(frames)[None], torch.tensor([len(frames)]))
    expected = (logits[0].exp().numpy() + clf.predict_proba(f)) / 2
    np.testing.assert_allclose(Ensemble(state).emissions(frames), expected)
    np.save(tmp_path / "turn.npy", frames)
    torch.save(state, tmp_path / "model.pt")
    out = infer(tmp_path / "model.pt", [tmp_path / "turn.npy"])
    assert out["turns"][0]["glosses"] == Ensemble(state)(frames)
