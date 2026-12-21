import numpy as np
import pytest

from personal_minds import LABELS, PersonalModel, distance, sample


def test_calibration_rejects_duplicates_and_exact_match_is_stable():
    rng = np.random.default_rng(7)
    inputs = [rng.normal(size=(20, 186)) for _ in LABELS]
    with pytest.raises(ValueError, match="Indistinguishable"):
        PersonalModel([inputs[0]] * 4)
    model = PersonalModel(inputs)
    for x, name in zip(inputs, LABELS):
        assert model.predict(x, {"radius": 0.5, "ratio": 0.7}) == name
        assert distance(sample(x), sample(x)) == 0
    assert model.predict(np.zeros((20, 186)), {"radius": 0.01, "ratio": 0.1}) is None
