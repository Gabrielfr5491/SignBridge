"""Unit tests for SignBridge 3D dataset mining, augmentation, person splitting and ONNX parity."""

from __future__ import annotations

import json
import math
from pathlib import Path

import numpy as np
import pandas as pd
import pytest
import torch

from dataset_miner import (
    FEATURES_PER_FRAME,
    FLAT_SEQUENCE_FLOATS,
    SEQUENCE_LENGTH,
    augment_sequence,
    convert_mediapipe_to_gltf,
    generate_bootstrap_dataset,
    mine_studio_directory,
    normalize_anatomical_frame,
    rotation_matrix_euler_deg,
    save_parquet,
    split_by_person,
)
from mvp_catalog import MVP_CONCEPT_IDS
from train_export_onnx import TemporalConvSignClassifier, TinyTestSignClassifier, export_verified_onnx


def test_mvp_catalog_has_40_unique_concepts() -> None:
    assert len(MVP_CONCEPT_IDS) == 40
    assert len(set(MVP_CONCEPT_IDS)) == 40


def test_mediapipe_to_gltf_and_anatomical_normalization_preserve_handedness_and_scale() -> None:
    pose_mp = np.zeros((33, 3), dtype=np.float32)
    pose_mp[11] = np.array([-0.2, 0.0, 0.0], dtype=np.float32)
    pose_mp[12] = np.array([0.2, 0.0, 0.0], dtype=np.float32)
    # In MediaPipe world space, -Y is physically upward and -Z is physically forward toward camera
    pose_mp[15] = np.array([0.0, -0.4, -0.4], dtype=np.float32)

    pose_gltf = convert_mediapipe_to_gltf(pose_mp)
    assert pose_gltf[15, 1] > 0.0
    assert pose_gltf[15, 2] > 0.0

    frame = normalize_anatomical_frame(pose_gltf, None, None)
    assert frame.shape == (FEATURES_PER_FRAME,)
    # Pose index 15 sits at slot (15 - 11) = 4 in upper_pose (span = 0.4m => normalized (0, +1, +1))
    norm_wrist = frame[4 * 3 : 4 * 3 + 3]
    assert np.allclose(norm_wrist, np.array([0.0, 1.0, 1.0], dtype=np.float32), atol=1e-5)
    # Missing hands must remain zeros
    assert np.allclose(frame[36:], 0.0)


def test_augment_rotation_keeps_positive_determinant_and_ten_degree_bound() -> None:
    rot = rotation_matrix_euler_deg(10.0, -10.0, 5.0)
    assert abs(float(np.linalg.det(rot)) - 1.0) < 1e-5

    rng = np.random.default_rng(7)
    base = rng.normal(0.0, 0.3, size=(SEQUENCE_LENGTH, FEATURES_PER_FRAME)).astype(np.float32)
    aug = augment_sequence(base, rng, max_angle_deg=10.0)
    assert aug.shape == (SEQUENCE_LENGTH, FEATURES_PER_FRAME)
    assert aug.dtype == np.float32
    assert not np.allclose(aug, base)
    assert math.isfinite(float(np.linalg.norm(aug)))


def test_person_split_has_zero_signer_leakage_and_parquet_roundtrips(tmp_path: Path) -> None:
    df = generate_bootstrap_dataset(
        language="LIBRAS",
        num_signers=8,
        reps_per_concept=1,
        augmentations_per_train_sample=1,
        seed=42,
    )

    train_signers = set(df.loc[df["split"] == "train", "signer_id"])
    val_signers = set(df.loc[df["split"] == "val", "signer_id"])
    test_signers = set(df.loc[df["split"] == "test", "signer_id"])

    assert train_signers.isdisjoint(val_signers)
    assert train_signers.isdisjoint(test_signers)
    assert val_signers.isdisjoint(test_signers)
    assert not bool(df.loc[df["split"] == "val", "is_augmented"].any())
    assert not bool(df.loc[df["split"] == "test", "is_augmented"].any())

    parquet_path = tmp_path / "sample.parquet"
    save_parquet(df, parquet_path)
    reloaded = pd.read_parquet(parquet_path)
    assert len(reloaded) == len(df)
    assert len(reloaded["features"].iloc[0]) == FLAT_SEQUENCE_FLOATS


def test_split_by_person_assigns_disjoint_sets() -> None:
    sample_df = pd.DataFrame(
        [{"signer_id": f"p{i}", "value": i} for i in range(10) for _ in range(2)]
    )
    train_df, val_df, test_df = split_by_person(sample_df, val_signers=2, test_signers=2, seed=9)
    assert set(train_df["signer_id"]).isdisjoint(val_df["signer_id"])
    assert set(train_df["signer_id"]).isdisjoint(test_df["signer_id"])
    assert set(val_df["signer_id"]).isdisjoint(test_df["signer_id"])


def test_tiny_onnx_export_passes_checker_and_ort_parity(tmp_path: Path) -> None:
    model = TinyTestSignClassifier()
    onnx_file = tmp_path / "tiny.onnx"
    max_diff = export_verified_onnx(model, onnx_file)
    assert onnx_file.exists()
    assert max_diff < 1e-4

def test_studio_import_requires_explicit_consent_identity_and_locale(tmp_path: Path) -> None:
    pose = np.zeros((33, 3), dtype=np.float32)
    pose[11, 0] = -0.2
    pose[12, 0] = 0.2
    frame = {"poseWorldLandmarks": pose.reshape(-1).tolist()}
    good = {
        "locale": "LIBRAS-BA",
        "conceptId": "VERB_HELP",
        "consentAccepted": True,
        "consentVersion": "v1",
        "landmarksOnly": True,
        "frames": [frame, frame],
    }
    records = [
        {**good, "signerId": f"signer-{idx}"} for idx in range(5)
    ] + [
        {**good, "signerId": " SIGNER-0 "},
        {**good, "signerId": "no-consent", "consentAccepted": False},
        {**good, "signerId": "no-version", "consentVersion": ""},
        {**good, "signerId": "wrong-locale", "locale": "LIBRAS-SP"},
        {**good, "signerId": "not-landmarks", "landmarksOnly": False},
        good,
    ]
    for i, record in enumerate(records):
        (tmp_path / f"{i}.json").write_text(json.dumps(record), encoding="utf-8")

    with pytest.raises(ValueError, match="No eligible consented studio captures"):
        mine_studio_directory(tmp_path)
    result = mine_studio_directory(tmp_path, locale="LIBRAS-BA", augmentations_per_train_sample=0)
    assert len(result) == 6
    assert result["signer_id"].nunique() == 5
    assert result.groupby("signer_id")["split"].nunique().eq(1).all()
    assert set(result["locale"]) == {"LIBRAS-BA"}


def test_temporal_conv_onnx_retains_input_and_output_contract(tmp_path: Path) -> None:
    model = TemporalConvSignClassifier()
    assert model(torch.zeros(2, SEQUENCE_LENGTH, FEATURES_PER_FRAME)).shape == (2, len(MVP_CONCEPT_IDS))
    assert export_verified_onnx(model, tmp_path / "conv.onnx") < 1e-4


def test_inverse_frequency_weights_use_only_observed_training_labels():
    from train_export_onnx import inverse_frequency_weights

    weights = inverse_frequency_weights(np.array([0, 0, 0, 1, 2, 2]), num_classes=4)
    torch.testing.assert_close(weights, torch.tensor([2. / 3., 2., 1., 0.]))
    torch.testing.assert_close(weights[:3] * torch.tensor([3., 1., 2.]), torch.full((3,), 2.))
