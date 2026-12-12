"""Dataset miner, anatomical normalizer, person-level splitter and kinematics augmenter for SignBridge 3D.

Produces canonical (T=30, F=162) float32 sequences in glTF 2.0 right-handed coordinate space (ADR 0002):
- Upper-body pose (MediaPipe pose indices 11..22): 12 landmarks * 3 = 36 floats
- Left hand landmarks (21 points): 63 floats (zeros if absent)
- Right hand landmarks (21 points): 63 floats (zeros if absent)
"""

from __future__ import annotations

import argparse
import json
import math
import sys
from concurrent.futures import ProcessPoolExecutor
from functools import partial
from pathlib import Path
from typing import Iterable

import numpy as np
import pandas as pd

from mvp_catalog import CONCEPT_TO_INDEX, MVP_CONCEPT_IDS

SEQUENCE_LENGTH = 30
POSE_UPPER_COUNT = 12  # pose indices 11..22 inclusive
HAND_LANDMARK_COUNT = 21
TOTAL_LANDMARK_TRIPLETS = POSE_UPPER_COUNT + HAND_LANDMARK_COUNT + HAND_LANDMARK_COUNT  # 54
FEATURES_PER_FRAME = TOTAL_LANDMARK_TRIPLETS * 3  # 162
FLAT_SEQUENCE_FLOATS = SEQUENCE_LENGTH * FEATURES_PER_FRAME  # 4860
MIN_SHOULDER_SPAN_METERS = 1e-4

TWO_HANDED_CONCEPTS = frozenset(
    {
        "VERB_WANT",
        "VERB_WAIT",
        "VERB_HELP",
        "SYMPTOM_PAIN",
        "NOUN_STOMACH",
        "NOUN_DOCTOR",
        "NOUN_MEDICINE",
        "URGENCY_EMERGENCY",
        "STATUS_WORSE",
        "NOUN_HOME",
        "NOUN_FAMILY",
        "NOUN_WORK",
        "COURTESY_THANK_YOU",
        "NOUN_VACCINE",
    }
)


def convert_mediapipe_to_gltf(points: np.ndarray) -> np.ndarray:
    """Converts (N, 3) MediaPipe world coordinates to glTF 2.0 space (x, -y, -z) with det=+1."""
    arr = np.asarray(points, dtype=np.float32)
    if arr.ndim != 2 or arr.shape[1] != 3:
        raise ValueError(f"Expected (N, 3) landmark array, got {arr.shape}")
    out = arr.copy()
    out[:, 1] *= -1.0
    out[:, 2] *= -1.0
    return out


def normalize_anatomical_frame(
    pose_gltf: np.ndarray,
    left_hand_gltf: np.ndarray | None,
    right_hand_gltf: np.ndarray | None,
) -> np.ndarray:
    """Normalizes upper-body pose and hands relative to shoulder midpoint and bi-acromial span."""
    pose = np.asarray(pose_gltf, dtype=np.float32)
    if pose.shape[0] < 23 or pose.shape[1] != 3:
        raise ValueError(f"Expected pose array with at least 23 landmarks, got {pose.shape}")

    left_shoulder = pose[11]
    right_shoulder = pose[12]
    origin = (left_shoulder + right_shoulder) * np.float32(0.5)
    span = float(np.linalg.norm(left_shoulder - right_shoulder))
    if not math.isfinite(span) or span < MIN_SHOULDER_SPAN_METERS:
        raise ValueError(f"Shoulder span must be >= {MIN_SHOULDER_SPAN_METERS}m, got {span}")

    upper_pose = (pose[11:23] - origin) / np.float32(span)

    def _norm_hand(hand: np.ndarray | None) -> np.ndarray:
        if hand is None or hand.size == 0:
            return np.zeros((HAND_LANDMARK_COUNT, 3), dtype=np.float32)
        h = np.asarray(hand, dtype=np.float32)
        if h.shape != (HAND_LANDMARK_COUNT, 3):
            raise ValueError(f"Expected hand shape (21, 3), got {h.shape}")
        if np.allclose(h, 0.0):
            return np.zeros((HAND_LANDMARK_COUNT, 3), dtype=np.float32)
        return (h - origin) / np.float32(span)

    norm_left = _norm_hand(left_hand_gltf)
    norm_right = _norm_hand(right_hand_gltf)
    frame = np.concatenate([upper_pose, norm_left, norm_right], axis=0).reshape(FEATURES_PER_FRAME)
    return frame.astype(np.float32, copy=False)


def resample_sequence(sequence: np.ndarray, target_frames: int = SEQUENCE_LENGTH) -> np.ndarray:
    """Linearly resamples an (N, F) landmark sequence to (target_frames, F) float32."""
    arr = np.asarray(sequence, dtype=np.float32)
    if arr.ndim != 2 or arr.shape[0] < 1 or arr.shape[1] != FEATURES_PER_FRAME:
        raise ValueError(
            f"Expected (N, {FEATURES_PER_FRAME}) sequence with N>=1, got {arr.shape}"
        )

    if arr.shape[0] == target_frames:
        return arr.copy()

    src_t = np.linspace(0.0, 1.0, num=arr.shape[0], dtype=np.float64)
    dst_t = np.linspace(0.0, 1.0, num=target_frames, dtype=np.float64)
    out = np.empty((target_frames, FEATURES_PER_FRAME), dtype=np.float32)
    for col in range(FEATURES_PER_FRAME):
        out[:, col] = np.interp(dst_t, src_t, arr[:, col]).astype(np.float32)
    return out


def rotation_matrix_euler_deg(rx_deg: float, ry_deg: float, rz_deg: float) -> np.ndarray:
    """Builds a proper SO(3) rotation matrix (det == +1) from small XYZ angles in degrees."""
    rx, ry, rz = np.deg2rad([rx_deg, ry_deg, rz_deg])
    cx, sx = math.cos(rx), math.sin(rx)
    cy, sy = math.cos(ry), math.sin(ry)
    cz, sz = math.cos(rz), math.sin(rz)

    rot_x = np.array([[1.0, 0.0, 0.0], [0.0, cx, -sx], [0.0, sx, cx]], dtype=np.float32)
    rot_y = np.array([[cy, 0.0, sy], [0.0, 1.0, 0.0], [-sy, 0.0, cy]], dtype=np.float32)
    rot_z = np.array([[cz, -sz, 0.0], [sz, cz, 0.0], [0.0, 0.0, 1.0]], dtype=np.float32)
    return (rot_z @ rot_y @ rot_x).astype(np.float32)


def augment_sequence(
    sequence: np.ndarray,
    rng: np.random.Generator,
    max_angle_deg: float = 10.0,
) -> np.ndarray:
    """Applies SO(3) rotation within ±max_angle_deg (never mirroring!), isotropic scale and jitter."""
    arr = np.asarray(sequence, dtype=np.float32)
    if arr.shape != (SEQUENCE_LENGTH, FEATURES_PER_FRAME):
        raise ValueError(f"Expected ({SEQUENCE_LENGTH}, {FEATURES_PER_FRAME}), got {arr.shape}")

    angles = rng.uniform(-max_angle_deg, max_angle_deg, size=3)
    rot = rotation_matrix_euler_deg(float(angles[0]), float(angles[1]), float(angles[2]))
    scale = np.float32(rng.uniform(0.92, 1.08))

    triplets = arr.reshape(SEQUENCE_LENGTH, TOTAL_LANDMARK_TRIPLETS, 3)
    rotated = np.einsum("ij,tkj->tki", rot, triplets) * scale

    noise = rng.normal(0.0, 0.008, size=rotated.shape).astype(np.float32)
    # Keep inactive hands near zero if hand was absent throughout sequence
    hand_active_mask = (np.abs(triplets).sum(axis=(0, 2), keepdims=True) > 1e-5).astype(np.float32)
    augmented = (rotated + noise * hand_active_mask).reshape(SEQUENCE_LENGTH, FEATURES_PER_FRAME)

    # Slight monotonic time warp (+ resample to fixed 30 frames)
    warp = float(rng.uniform(0.92, 1.08))
    warped_idx = np.clip(np.linspace(0.0, SEQUENCE_LENGTH - 1.0, SEQUENCE_LENGTH) * warp, 0.0, SEQUENCE_LENGTH - 1.0)
    out = np.empty_like(augmented)
    base_idx = np.arange(SEQUENCE_LENGTH, dtype=np.float64)
    for col in range(FEATURES_PER_FRAME):
        out[:, col] = np.interp(warped_idx, base_idx, augmented[:, col]).astype(np.float32)
    return out


def split_by_person(
    df: pd.DataFrame,
    val_signers: int = 2,
    test_signers: int = 2,
    seed: int = 42,
) -> tuple[pd.DataFrame, pd.DataFrame, pd.DataFrame]:
    """Partitions dataset rows strictly by signer_id so unseen test people never leak into train/val."""
    if "signer_id" not in df.columns:
        raise ValueError("DataFrame must contain a 'signer_id' column.")

    unique_signers = sorted(df["signer_id"].astype(str).unique().tolist())
    required = val_signers + test_signers + 1
    if len(unique_signers) < required:
        raise ValueError(
            f"Need at least {required} unique signers for person split, found {len(unique_signers)}"
        )

    rng = np.random.default_rng(seed)
    shuffled = list(unique_signers)
    rng.shuffle(shuffled)

    test_ids = set(shuffled[:test_signers])
    val_ids = set(shuffled[test_signers : test_signers + val_signers])
    train_ids = set(shuffled[test_signers + val_signers :])

    train_df = df[df["signer_id"].isin(train_ids)].copy()
    val_df = df[df["signer_id"].isin(val_ids)].copy()
    test_df = df[df["signer_id"].isin(test_ids)].copy()

    train_df["split"] = "train"
    val_df["split"] = "val"
    test_df["split"] = "test"
    return train_df, val_df, test_df


def _concept_prototype_params(concept_idx: int, language: str) -> dict[str, np.ndarray | float | bool]:
    rng = np.random.default_rng(10_000 + concept_idx * 97 + (0 if language == "LIBRAS" else 1))
    concept_id = MVP_CONCEPT_IDS[concept_idx]
    two_handed = concept_id in TWO_HANDED_CONCEPTS

    anchor = rng.uniform([-0.42, -0.30, 0.24], [0.42, 0.42, 0.58]).astype(np.float32)
    delta = rng.uniform([-0.28, -0.22, -0.20], [0.28, 0.24, 0.24]).astype(np.float32)
    arc = rng.uniform([-0.14, -0.14, -0.10], [0.14, 0.14, 0.12]).astype(np.float32)
    if float(np.linalg.norm(delta)) < 0.08:
        delta[1] += 0.14

    if concept_id in {"NOUN_HEAD", "VERB_KNOW", "VERB_UNDERSTAND", "COURTESY_THANK_YOU"}:
        anchor[1] = 0.42 + (concept_idx % 4) * 0.03
        anchor[2] = 0.26
    elif concept_id in {"NOUN_CHEST", "COURTESY_PLEASE", "COURTESY_SORRY"}:
        anchor[0] = 0.04
        anchor[1] = -0.08
        anchor[2] = 0.22
    elif concept_id == "NOUN_STOMACH":
        anchor[0] = 0.0
        anchor[1] = -0.34
        anchor[2] = 0.22

    # Subtle kinematic difference between LIBRAS and ASL prototypes
    if language == "ASL":
        anchor = anchor * np.float32(0.92) + np.array([0.04, 0.03, 0.02], dtype=np.float32)

    wrist_rot = rng.uniform(-0.85, 0.85, size=3).astype(np.float32)
    finger_curls = rng.uniform(0.10, 0.95, size=5).astype(np.float32)
    freq_cycles = float(rng.choice([1.0, 1.5, 2.0]))

    return {
        "two_handed": two_handed,
        "anchor": anchor,
        "delta": delta,
        "arc": arc,
        "wrist_rot": wrist_rot,
        "finger_curls": finger_curls,
        "freq_cycles": freq_cycles,
    }


def _build_hand_21_gltf(wrist: np.ndarray, wrist_rot: np.ndarray, finger_curls: np.ndarray, handedness_sign: float) -> np.ndarray:
    rot = rotation_matrix_euler_deg(
        float(wrist_rot[0] * 45.0),
        float(wrist_rot[1] * 45.0 * handedness_sign),
        float(wrist_rot[2] * 35.0 * handedness_sign),
    )
    hand = np.zeros((HAND_LANDMARK_COUNT, 3), dtype=np.float32)
    hand[0] = wrist

    offsets_x = [-0.055 * handedness_sign, -0.025 * handedness_sign, 0.0, 0.025 * handedness_sign, 0.05 * handedness_sign]
    lengths = [0.032, 0.045, 0.050, 0.046, 0.038]
    for f_idx in range(5):
        curl = float(finger_curls[f_idx])
        knuckle = np.array([offsets_x[f_idx], 0.09, 0.01], dtype=np.float32)
        seg = lengths[f_idx]
        pts = [knuckle]
        cur_angle = curl * 0.45
        for j in range(1, 4):
            cur_angle += curl * 0.52
            dx = 0.0
            dy = seg * math.cos(cur_angle) * 0.72
            dz = seg * math.sin(cur_angle) * 0.72
            pts.append(pts[-1] + np.array([dx, dy, dz], dtype=np.float32))
        base_idx = 1 + f_idx * 4
        for j in range(4):
            hand[base_idx + j] = wrist + rot @ pts[j]
    return hand


def _synthesize_sample(
    concept_idx: int,
    signer_profile: dict[str, np.ndarray | float],
    language: str,
    rng: np.random.Generator,
) -> np.ndarray:
    proto = _concept_prototype_params(concept_idx, language)
    shoulder_span = float(signer_profile["shoulder_span"])
    tempo = float(signer_profile["tempo"])
    amp = float(signer_profile["amplitude"])
    bias = signer_profile["bias"]  # (3,)
    arm_ratio = float(signer_profile["arm_ratio"])

    left_shoulder = np.array([-0.5 * shoulder_span, 0.0, 0.0], dtype=np.float32)
    right_shoulder = np.array([0.5 * shoulder_span, 0.0, 0.0], dtype=np.float32)

    anchor = proto["anchor"] * shoulder_span * amp + bias * shoulder_span
    delta = proto["delta"] * shoulder_span * amp
    arc = proto["arc"] * shoulder_span
    wrist_rot = proto["wrist_rot"] + rng.normal(0.0, 0.06, size=3).astype(np.float32)
    curls = np.clip(proto["finger_curls"] + rng.normal(0.0, 0.05, size=5), 0.0, 1.0).astype(np.float32)
    freq = float(proto["freq_cycles"])
    two_handed = bool(proto["two_handed"])

    frames = np.empty((SEQUENCE_LENGTH, FEATURES_PER_FRAME), dtype=np.float32)
    phase_shift = float(rng.uniform(-0.08, 0.08))

    for t_idx in range(SEQUENCE_LENGTH):
        u_raw = t_idx / (SEQUENCE_LENGTH - 1.0)
        u = float(np.clip(u_raw * tempo + phase_shift, 0.0, 1.0))
        envelope = math.sin(math.pi * u)
        osc = math.sin(2.0 * math.pi * freq * u)

        rw = right_shoulder * 0.65 + np.array([0.08, -0.52, 0.14], dtype=np.float32) * shoulder_span * arm_ratio
        right_wrist = (1.0 - envelope) * rw + envelope * (anchor + delta * (u - 0.5) + arc * osc)
        right_elbow = np.array([right_shoulder[0] + 0.18 * shoulder_span, -0.46 * shoulder_span * arm_ratio, -0.05 * shoulder_span], dtype=np.float32)
        right_elbow += 0.35 * (right_wrist - rw)

        lw_rest = left_shoulder * 0.65 + np.array([-0.08, -0.58, 0.08], dtype=np.float32) * shoulder_span * arm_ratio
        if two_handed:
            left_anchor = np.array([-anchor[0], anchor[1] * 0.92, anchor[2]], dtype=np.float32)
            left_wrist = (1.0 - envelope) * lw_rest + envelope * (left_anchor - delta * np.array([1.0, -1.0, -1.0], dtype=np.float32) * (u - 0.5))
            left_hand = _build_hand_21_gltf(left_wrist, wrist_rot, curls, handedness_sign=-1.0)
        else:
            left_wrist = lw_rest + rng.normal(0.0, 0.004, size=3).astype(np.float32)
            left_hand = None

        left_elbow = np.array([left_shoulder[0] - 0.18 * shoulder_span, -0.50 * shoulder_span * arm_ratio, -0.04 * shoulder_span], dtype=np.float32)
        left_elbow += 0.25 * (left_wrist - lw_rest)

        pose_gltf = np.zeros((33, 3), dtype=np.float32)
        pose_gltf[11] = left_shoulder
        pose_gltf[12] = right_shoulder
        pose_gltf[13] = left_elbow
        pose_gltf[14] = right_elbow
        pose_gltf[15] = left_wrist
        pose_gltf[16] = right_wrist
        pose_gltf[17] = left_wrist + np.array([-0.03, -0.04, 0.02], dtype=np.float32) * shoulder_span
        pose_gltf[18] = right_wrist + np.array([0.03, -0.04, 0.02], dtype=np.float32) * shoulder_span
        pose_gltf[19] = left_wrist + np.array([0.0, -0.05, 0.03], dtype=np.float32) * shoulder_span
        pose_gltf[20] = right_wrist + np.array([0.0, -0.05, 0.03], dtype=np.float32) * shoulder_span
        pose_gltf[21] = left_wrist + np.array([0.03, -0.03, 0.02], dtype=np.float32) * shoulder_span
        pose_gltf[22] = right_wrist + np.array([-0.03, -0.03, 0.02], dtype=np.float32) * shoulder_span

        right_hand = _build_hand_21_gltf(right_wrist, wrist_rot, curls, handedness_sign=1.0)
        pose_gltf += rng.normal(0.0, 0.005 * shoulder_span, size=pose_gltf.shape).astype(np.float32)
        pose_gltf[11] = left_shoulder
        pose_gltf[12] = right_shoulder

        frames[t_idx] = normalize_anatomical_frame(pose_gltf, left_hand, right_hand)

    return frames


def generate_bootstrap_dataset(
    language: str = "LIBRAS",
    num_signers: int = 12,
    reps_per_concept: int = 6,
    augmentations_per_train_sample: int = 2,
    seed: int = 42,
) -> pd.DataFrame:
    """Builds a multi-signer synthetic kinematic dataset with strict person-level splits and train-only augmentation."""
    lang = language.strip().upper()
    rng = np.random.default_rng(seed + (100 if lang == "ASL" else 0))

    signer_profiles: list[tuple[str, dict[str, np.ndarray | float]]] = []
    for s in range(1, num_signers + 1):
        signer_id = f"signer_{s:02d}"
        signer_profiles.append(
            (
                signer_id,
                {
                    "shoulder_span": float(rng.uniform(0.32, 0.44)),
                    "arm_ratio": float(rng.uniform(0.90, 1.12)),
                    "tempo": float(rng.uniform(0.86, 1.16)),
                    "amplitude": float(rng.uniform(0.86, 1.16)),
                    "bias": rng.normal(0.0, 0.04, size=3).astype(np.float32),
                },
            )
        )

    base_rows: list[dict[str, object]] = []
    sample_counter = 0
    for signer_id, profile in signer_profiles:
        for class_idx, concept_id in enumerate(MVP_CONCEPT_IDS):
            for _rep in range(reps_per_concept):
                sample_counter += 1
                seq = _synthesize_sample(class_idx, profile, lang, rng)
                base_rows.append(
                    {
                        "sample_id": f"{lang.lower()}_{sample_counter:05d}",
                        "signer_id": signer_id,
                        "language": lang,
                        "concept_id": concept_id,
                        "class_index": class_idx,
                        "is_augmented": False,
                        "features": seq.reshape(FLAT_SEQUENCE_FLOATS).tolist(),
                    }
                )

    base_df = pd.DataFrame(base_rows)
    train_df, val_df, test_df = split_by_person(base_df, val_signers=2, test_signers=2, seed=seed)

    aug_rows: list[dict[str, object]] = []
    if augmentations_per_train_sample > 0:
        for _, row in train_df.iterrows():
            seq = np.asarray(row["features"], dtype=np.float32).reshape(SEQUENCE_LENGTH, FEATURES_PER_FRAME)
            for a_idx in range(augmentations_per_train_sample):
                aug_seq = augment_sequence(seq, rng, max_angle_deg=10.0)
                aug_rows.append(
                    {
                        "sample_id": f"{row['sample_id']}_aug{a_idx + 1}",
                        "signer_id": row["signer_id"],
                        "language": row["language"],
                        "concept_id": row["concept_id"],
                        "class_index": int(row["class_index"]),
                        "is_augmented": True,
                        "split": "train",
                        "features": aug_seq.reshape(FLAT_SEQUENCE_FLOATS).tolist(),
                    }
                )

    parts = [train_df, pd.DataFrame(aug_rows), val_df, test_df] if aug_rows else [train_df, val_df, test_df]
    combined = pd.concat(parts, ignore_index=True)
    return combined


def mine_studio_directory(
    input_dir: Path,
    language: str = "LIBRAS",
    augmentations_per_train_sample: int = 2,
    seed: int = 42,
    locale: str | None = None,
) -> pd.DataFrame:
    """Ingest only consented studio landmarks with an explicit signer and matching locale."""
    language = language.strip().upper()
    expected_locale = (locale or {"LIBRAS": "LIBRAS-BR", "ASL": "ASL-US"}[language]).strip().upper()
    if expected_locale not in {"LIBRAS-BR", "LIBRAS-BA", "LIBRAS-SP", "ASL-US"} or not expected_locale.startswith(language + "-"):
        raise ValueError("Studio locale must be a supported variant of the requested language.")
    rows: list[dict[str, object]] = []
    json_files = sorted(input_dir.rglob("*.json"))
    if not json_files:
        raise FileNotFoundError(f"No landmarks-only JSON files found in '{input_dir}'.")

    for idx, json_path in enumerate(json_files):
        payload = json.loads(json_path.read_text(encoding="utf-8"))
        if not isinstance(payload, dict):
            continue
        if (
            payload.get("consentAccepted") is not True
            or payload.get("landmarksOnly") is not True
            or not isinstance(payload.get("consentVersion"), str)
            or not payload["consentVersion"].strip()
            or str(payload.get("locale", "")).strip().upper() != expected_locale
        ):
            continue
        concept_id = str(payload.get("conceptId", "")).strip().upper()
        raw_signer = payload.get("signerId") or payload.get("participantId")
        frames_raw = payload.get("frames")
        if (
            concept_id not in CONCEPT_TO_INDEX
            or not isinstance(raw_signer, str)
            or not raw_signer.strip()
            or not isinstance(frames_raw, list)
            or len(frames_raw) < 2
        ):
            continue
        signer_id = raw_signer.strip().casefold()
        seq_list: list[np.ndarray] = []
        for frame in frames_raw:
            pose = convert_mediapipe_to_gltf(np.asarray(frame["poseWorldLandmarks"], dtype=np.float32).reshape(-1, 3))
            left = frame.get("leftHandWorldLandmarks") or None
            right = frame.get("rightHandWorldLandmarks") or None
            left_arr = convert_mediapipe_to_gltf(np.asarray(left, dtype=np.float32).reshape(HAND_LANDMARK_COUNT, 3)) if left else None
            right_arr = convert_mediapipe_to_gltf(np.asarray(right, dtype=np.float32).reshape(HAND_LANDMARK_COUNT, 3)) if right else None
            seq_list.append(normalize_anatomical_frame(pose, left_arr, right_arr))

        seq = resample_sequence(np.stack(seq_list, axis=0), SEQUENCE_LENGTH)
        if not np.isfinite(seq).all():
            continue
        rows.append(
            {
                "sample_id": f"studio_{idx:05d}",
                "signer_id": signer_id,
                "language": language,
                "locale": expected_locale,
                "concept_id": concept_id,
                "class_index": CONCEPT_TO_INDEX[concept_id],
                "is_augmented": False,
                "features": seq.reshape(FLAT_SEQUENCE_FLOATS).tolist(),
            }
        )

    if not rows:
        raise ValueError(f"No eligible consented studio captures for {expected_locale}.")
    df = pd.DataFrame(rows)
    train_df, val_df, test_df = split_by_person(df, seed=seed)
    rng = np.random.default_rng(seed)
    aug_rows: list[dict[str, object]] = []
    for _, row in train_df.iterrows():
        seq = np.asarray(row["features"], dtype=np.float32).reshape(SEQUENCE_LENGTH, FEATURES_PER_FRAME)
        for a_idx in range(augmentations_per_train_sample):
            aug_seq = augment_sequence(seq, rng, max_angle_deg=10.0)
            aug_rows.append(
                {
                    **row.to_dict(),
                    "sample_id": f"{row['sample_id']}_aug{a_idx + 1}",
                    "is_augmented": True,
                    "split": "train",
                    "features": aug_seq.reshape(FLAT_SEQUENCE_FLOATS).tolist(),
                }
            )
    parts = [train_df, pd.DataFrame(aug_rows), val_df, test_df] if aug_rows else [train_df, val_df, test_df]
    return pd.concat(parts, ignore_index=True)


def _mine_video_clip(
    item: tuple[int, Path],
    *,
    language: str,
    model_path: Path,
    concept_indices: dict[str, int] | None = None,
) -> dict[str, object] | None:
    idx, video_path = item
    mapping = CONCEPT_TO_INDEX if concept_indices is None else concept_indices
    try:
        import cv2
        import mediapipe as mp
    except ImportError as exc:
        raise RuntimeError(
            "Video mining mode requires optional dependencies: 'uv sync --project tools --extra video'."
        ) from exc

    cv2.setNumThreads(1)
    options = mp.tasks.vision.HolisticLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(
            model_asset_path=str(model_path), delegate=mp.tasks.BaseOptions.Delegate.CPU
        ),
        running_mode=mp.tasks.vision.RunningMode.VIDEO,
    )
    def _points(landmarks):
        return np.asarray([[lm.x, lm.y, lm.z] for lm in landmarks], dtype=np.float32)

    concept_id = video_path.parent.name.strip().upper()
    signer_id = video_path.parent.parent.name.strip().casefold()
    if concept_id not in mapping or not signer_id:
        return None
    seq_frames: list[np.ndarray] = []
    cap = cv2.VideoCapture(str(video_path))
    try:
        fps = cap.get(cv2.CAP_PROP_FPS)
        if not math.isfinite(fps) or fps <= 0:
            raise ValueError(f"Video has no valid frame rate: {video_path.name}")
        frame_index = 0
        next_sample_ms = 0
        sampling_interval_ms = 1_000 / 15
        # Reset landmark tracking at each clip boundary, including between different people.
        with mp.tasks.vision.HolisticLandmarker.create_from_options(options) as holistic:
            while True:
                ok, bgr = cap.read()
                if not ok:
                    break
                timestamp_ms = int(frame_index * 1_000 / fps)
                frame_index += 1
                if timestamp_ms < next_sample_ms:
                    continue
                next_sample_ms += sampling_interval_ms
                height, width = bgr.shape[:2]
                scale = min(1.0, 640 / max(height, width))
                if scale < 1.0:
                    bgr = cv2.resize(bgr, (round(width * scale), round(height * scale)), interpolation=cv2.INTER_AREA)
                rgb = cv2.cvtColor(bgr, cv2.COLOR_BGR2RGB)
                image = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)
                result = holistic.detect_for_video(image, timestamp_ms)
                if len(result.pose_world_landmarks) < 23:
                    continue
                pose_gltf = convert_mediapipe_to_gltf(_points(result.pose_world_landmarks))
                left = result.left_hand_world_landmarks
                right = result.right_hand_world_landmarks
                left_gltf = convert_mediapipe_to_gltf(_points(left)) if len(left) == 21 else None
                right_gltf = convert_mediapipe_to_gltf(_points(right)) if len(right) == 21 else None
                span = float(np.linalg.norm(pose_gltf[11] - pose_gltf[12]))
                if not math.isfinite(span) or span < MIN_SHOULDER_SPAN_METERS:
                    continue
                feature = normalize_anatomical_frame(pose_gltf, left_gltf, right_gltf)
                if np.isfinite(feature).all():
                    seq_frames.append(feature)
    finally:
        cap.release()

    if len(seq_frames) < 4 or not any(np.any(f[POSE_UPPER_COUNT * 3:]) for f in seq_frames):
        return None

    resampled = resample_sequence(np.stack(seq_frames, axis=0), SEQUENCE_LENGTH)
    return {
        "sample_id": f"vid_{idx:05d}",
        "signer_id": signer_id,
        "language": language.strip().upper(),
        "concept_id": concept_id,
        "class_index": mapping[concept_id],
        "is_augmented": False,
        "features": resampled.reshape(FLAT_SEQUENCE_FLOATS).tolist(),
    }


def split_video_holdout(
    df: pd.DataFrame, val_people: tuple[str, ...], test_people: tuple[str, ...]
) -> tuple[pd.DataFrame, pd.DataFrame, pd.DataFrame]:
    """Freeze signer groups chosen before extraction, not after seeing scores."""
    unique = set(df["signer_id"])
    val_ids, test_ids = set(val_people), set(test_people)
    if not val_ids or not test_ids or val_ids & test_ids:
        raise ValueError("Validation and test need separate nonempty signer sets.")
    if not (val_ids | test_ids) <= unique or not unique - val_ids - test_ids:
        raise ValueError("Holdout signer unavailable or no signer left for training.")
    groups = (unique - val_ids - test_ids, val_ids, test_ids)
    parts = []
    labels = set(df["class_index"])
    for name, group in zip(("train", "val", "test"), groups, strict=True):
        part = df[df["signer_id"].isin(group)].copy()
        if set(part["class_index"]) != labels:
            raise ValueError(f"Not all labels have usable clips in {name}.")
        part["split"] = name
        parts.append(part)
    return parts[0], parts[1], parts[2]


def mine_video_directory(
    input_dir: Path,
    language: str = "LIBRAS",
    augmentations_per_train_sample: int = 2,
    seed: int = 42,
    model_path: Path = Path("frontend/public/assets/mediapipe/holistic_landmarker.task"),
    workers: int = 1,
    val_people: tuple[str, ...] = (),
    test_people: tuple[str, ...] = (),
) -> pd.DataFrame:
    """Extract Tasks world landmarks from verified-license <signer_id>/<concept_id> clips."""
    if not model_path.is_file():
        raise FileNotFoundError(f"Holistic Landmarker model not found: {model_path}")
    video_paths = sorted(
        p for p in input_dir.rglob("*") if p.suffix.lower() in {".mp4", ".mov", ".webm", ".avi"}
    )
    if not video_paths:
        raise FileNotFoundError(f"No video files found in '{input_dir}'.")

    extract = partial(_mine_video_clip, language=language, model_path=model_path)
    if workers == 1:
        results = map(extract, enumerate(video_paths))
        rows = [result for result in results if result is not None]
    else:
        with ProcessPoolExecutor(max_workers=workers) as pool:
            rows = []
            for index, result in enumerate(pool.map(extract, enumerate(video_paths)), start=1):
                if result is not None:
                    rows.append(result)
                if index % 10 == 0 or index == len(video_paths):
                    print(f"Landmarks: {index}/{len(video_paths)} clips", file=sys.stderr, flush=True)
    if not rows:
        raise RuntimeError(f"No valid MVP concept sequences extracted from '{input_dir}'.")

    return assemble_video_dataset(
        pd.DataFrame(rows), augmentations_per_train_sample, seed, val_people, test_people,
    )


def assemble_video_dataset(
    df: pd.DataFrame,
    augmentations_per_train_sample: int,
    seed: int,
    val_people: tuple[str, ...] = (),
    test_people: tuple[str, ...] = (),
) -> pd.DataFrame:
    if val_people or test_people:
        train_df, val_df, test_df = split_video_holdout(df, val_people, test_people)
    else:
        train_df, val_df, test_df = split_by_person(df, seed=seed)
    rng = np.random.default_rng(seed)
    aug_rows: list[dict[str, object]] = []
    for _, row in train_df.iterrows():
        seq = np.asarray(row["features"], dtype=np.float32).reshape(SEQUENCE_LENGTH, FEATURES_PER_FRAME)
        for a_idx in range(augmentations_per_train_sample):
            aug_seq = augment_sequence(seq, rng, max_angle_deg=10.0)
            aug_rows.append(
                {
                    **row.to_dict(),
                    "sample_id": f"{row['sample_id']}_aug{a_idx + 1}",
                    "is_augmented": True,
                    "split": "train",
                    "features": aug_seq.reshape(FLAT_SEQUENCE_FLOATS).tolist(),
                }
            )
    parts = [train_df, pd.DataFrame(aug_rows), val_df, test_df] if aug_rows else [train_df, val_df, test_df]
    return pd.concat(parts, ignore_index=True)


def save_parquet(df: pd.DataFrame, output_path: Path) -> None:
    """Persists dataset DataFrame as compressed Parquet without storing any raw video frames."""
    output_path.parent.mkdir(parents=True, exist_ok=True)
    df.to_parquet(output_path, index=False, engine="pyarrow")


def parse_args(argv: Iterable[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="SignBridge 3D dataset miner and Parquet exporter")
    parser.add_argument("--mode", choices=("bootstrap-synthetic", "studio", "video"), required=True)
    parser.add_argument("--language", default="LIBRAS", choices=("LIBRAS", "ASL"))
    parser.add_argument("--holistic-model", type=Path, default=Path("frontend/public/assets/mediapipe/holistic_landmarker.task"))
    parser.add_argument("--video-workers", type=int, choices=range(1, 5), default=1)
    parser.add_argument("--video-val-people", nargs="+", default=())
    parser.add_argument("--video-test-people", nargs="+", default=())
    parser.add_argument("--input-dir", type=Path, default=None)
    parser.add_argument("--studio-locale", help="Exact studio variant, e.g. LIBRAS-BA (default: language standard).")
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--signers", type=int, default=12)
    parser.add_argument("--reps", type=int, default=6)
    parser.add_argument("--augmentations", type=int, default=2)
    parser.add_argument("--seed", type=int, default=42)
    return parser.parse_args(list(argv) if argv is not None else None)


def main(argv: Iterable[str] | None = None) -> int:
    args = parse_args(argv)
    if args.mode == "bootstrap-synthetic":
        df = generate_bootstrap_dataset(
            language=args.language,
            num_signers=args.signers,
            reps_per_concept=args.reps,
            augmentations_per_train_sample=args.augmentations,
            seed=args.seed,
        )
    elif args.mode == "studio":
        if args.input_dir is None:
            raise SystemExit("--input-dir is required for studio mode.")
        df = mine_studio_directory(args.input_dir, args.language, args.augmentations, args.seed, args.studio_locale)
    else:
        if args.input_dir is None:
            raise SystemExit("--input-dir is required for video mode.")
        df = mine_video_directory(
            args.input_dir, args.language, args.augmentations, args.seed, args.holistic_model,
            args.video_workers, tuple(args.video_val_people), tuple(args.video_test_people),
        )

    save_parquet(df, args.output)
    print(
        json.dumps(
            {
                "output": str(args.output),
                "language": args.language,
                "totalRows": int(len(df)),
                "trainRows": int((df["split"] == "train").sum()),
                "valRows": int((df["split"] == "val").sum()),
                "testRows": int((df["split"] == "test").sum()),
                "classes": int(df["class_index"].nunique()),
                "uniqueSigners": int(df["signer_id"].nunique()),
            }
        )
    )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
