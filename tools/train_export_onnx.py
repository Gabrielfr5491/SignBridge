"""Trains TemporalSignClassifier (PyTorch BiGRU) on person-split Parquet datasets and exports validated ONNX."""

from __future__ import annotations

import argparse
import json
from pathlib import Path
from typing import Iterable

import numpy as np
import onnx
import onnxruntime as ort
import pandas as pd
import torch
import torch.nn as nn
from sklearn.metrics import accuracy_score, classification_report, confusion_matrix, f1_score
from torch.utils.data import DataLoader, TensorDataset

from dataset_miner import FEATURES_PER_FRAME, POSE_UPPER_COUNT, SEQUENCE_LENGTH
from landmark_occlusion import (
    SCENARIOS, drift_hands, mask_hands, mix_short_and_long_single_hand_gaps, mix_training_occlusion,
)
from mvp_catalog import MVP_CONCEPT_IDS


class TemporalSignClassifier(nn.Module):
    """Lightweight bidirectional GRU temporal classifier taking (batch, 30, 162) float32 landmarks."""

    def __init__(self, input_dim: int = FEATURES_PER_FRAME, num_classes: int = len(MVP_CONCEPT_IDS)) -> None:
        super().__init__()
        self.proj = nn.Sequential(
            nn.Linear(input_dim, 128),
            nn.LayerNorm(128),
            nn.GELU(),
            nn.Dropout(0.15),
        )
        self.gru = nn.GRU(
            input_size=128,
            hidden_size=96,
            num_layers=1,
            batch_first=True,
            bidirectional=True,
        )
        self.head = nn.Sequential(
            nn.Linear(384, 128),
            nn.GELU(),
            nn.Linear(128, num_classes),
        )

    def forward(self, landmarks: torch.Tensor) -> torch.Tensor:
        x = self.proj(landmarks)
        seq_out, _ = self.gru(x)
        mean_pool = seq_out.mean(dim=1)
        max_pool = torch.amax(seq_out, dim=1)
        pooled = torch.cat([mean_pool, max_pool], dim=1)
        return self.head(pooled)


class TemporalConvSignClassifier(nn.Module):
    """Experimental parallel temporal network with the existing ONNX input/output contract."""

    def __init__(self, input_dim: int = FEATURES_PER_FRAME, num_classes: int = len(MVP_CONCEPT_IDS)) -> None:
        super().__init__()
        self.temporal = nn.Sequential(
            nn.Conv1d(input_dim, 64, kernel_size=1),
            nn.ReLU(),
            nn.Conv1d(64, 64, kernel_size=5, padding=2),
            nn.ReLU(),
            nn.Conv1d(64, 64, kernel_size=5, dilation=2, padding=4),
            nn.ReLU(),
        )
        self.head = nn.Linear(192, num_classes)

    def forward(self, landmarks: torch.Tensor) -> torch.Tensor:
        x = self.temporal(landmarks.transpose(1, 2))
        direction = x[:, :, -1] - x[:, :, 0]
        return self.head(torch.cat((x.mean(dim=2), x.amax(dim=2), direction), dim=1))


class TinyTestSignClassifier(nn.Module):
    """Compact deterministic ONNX model matching [B, 30, 162] -> [B, 40] contract for CI tests."""

    def __init__(self, input_dim: int = FEATURES_PER_FRAME, num_classes: int = len(MVP_CONCEPT_IDS)) -> None:
        super().__init__()
        self.net = nn.Sequential(
            nn.Linear(input_dim, 16),
            nn.ReLU(),
            nn.Linear(16, num_classes),
        )

    def forward(self, landmarks: torch.Tensor) -> torch.Tensor:
        pooled = landmarks.mean(dim=1)
        return self.net(pooled)


def _set_seed(seed: int) -> None:
    np.random.seed(seed)
    torch.manual_seed(seed)


def _extract_split_tensors(df: pd.DataFrame) -> tuple[np.ndarray, np.ndarray]:
    x = np.stack(df["features"].to_numpy()).astype(np.float32).reshape(-1, SEQUENCE_LENGTH, FEATURES_PER_FRAME)
    y = df["class_index"].to_numpy(dtype=np.int64)
    return x, y


def validate_no_person_leakage(train_df: pd.DataFrame, val_df: pd.DataFrame, test_df: pd.DataFrame) -> None:
    """Asserts strict signer separation across splits and ensures no augmented rows in val/test."""
    train_signers = set(train_df["signer_id"].astype(str))
    val_signers = set(val_df["signer_id"].astype(str))
    test_signers = set(test_df["signer_id"].astype(str))

    if not train_signers.isdisjoint(val_signers):
        raise ValueError("Signer leakage detected between train and val splits.")
    if not train_signers.isdisjoint(test_signers):
        raise ValueError("Signer leakage detected between train and test splits.")
    if not val_signers.isdisjoint(test_signers):
        raise ValueError("Signer leakage detected between val and test splits.")

    if bool(val_df["is_augmented"].any()) or bool(test_df["is_augmented"].any()):
        raise ValueError("Augmented rows must not exist inside val or test splits.")


def export_verified_onnx(model: nn.Module, onnx_path: Path) -> float:
    """Exports PyTorch model to ONNX opset 17, runs onnx.checker and measures ORT numeric parity."""
    onnx_path.parent.mkdir(parents=True, exist_ok=True)
    model_cpu = model.eval().cpu()
    dummy = torch.randn(1, SEQUENCE_LENGTH, FEATURES_PER_FRAME, dtype=torch.float32)

    torch.onnx.export(
        model_cpu,
        (dummy,),
        str(onnx_path),
        export_params=True,
        opset_version=17,
        do_constant_folding=True,
        input_names=["landmarks"],
        output_names=["logits"],
        dynamic_axes={"landmarks": {0: "batch_size"}, "logits": {0: "batch_size"}},
        dynamo=False,
    )

    proto = onnx.load(str(onnx_path))
    onnx.checker.check_model(proto)

    sample = np.random.default_rng(123).normal(0.0, 0.25, size=(2, SEQUENCE_LENGTH, FEATURES_PER_FRAME)).astype(np.float32)
    with torch.no_grad():
        torch_out = model_cpu(torch.from_numpy(sample)).numpy()

    session = ort.InferenceSession(str(onnx_path), providers=["CPUExecutionProvider"])
    ort_out = session.run(["logits"], {"landmarks": sample})[0]
    max_abs_diff = float(np.max(np.abs(torch_out - ort_out)))
    if max_abs_diff >= 1e-4:
        raise RuntimeError(f"ONNX numerical parity failed for '{onnx_path}': max_abs_diff={max_abs_diff}")
    return max_abs_diff


def pose_only_windows(landmarks: torch.Tensor) -> torch.Tensor:
    """Synthetic negatives lack both tracked hands; static valid signs are not labeled negative."""
    body_only = landmarks.clone()
    body_only[:, :, POSE_UPPER_COUNT * 3:] = 0
    return body_only


def uniform_negative_loss(logits: torch.Tensor) -> torch.Tensor:
    return -torch.log_softmax(logits, dim=-1).mean()


def inverse_frequency_weights(labels: np.ndarray, num_classes: int) -> torch.Tensor:
    """Equalize total training influence per observed sign, not per recording."""
    counts = np.bincount(labels, minlength=num_classes)
    if counts.size != num_classes or counts.sum() == 0:
        raise ValueError("Class weights require at least one valid training label.")
    observed = counts > 0
    weights = np.zeros(num_classes, dtype=np.float32)
    weights[observed] = len(labels) / (observed.sum() * counts[observed])
    return torch.from_numpy(weights)


def train_and_export(
    dataset_path: Path,
    onnx_output: Path,
    labels_output: Path,
    metrics_output: Path,
    epochs: int = 18,
    batch_size: int = 64,
    learning_rate: float = 1.5e-3,
    seed: int = 42,
    tiny_fixture_output: Path | None = None,
    architecture: str = "bigru",
    dataset_source: str = "unknown",
    train_occlusion: bool = False,
    experimental_vocabulary: tuple[str, ...] | None = None,
    train_pose_rejection: bool = False,
    balance_classes: bool = False,
    train_hand_drift: bool = False,
    train_short_hand_gaps: bool = False,
    train_single_hand_mix: bool = False,
) -> dict[str, object]:
    if (train_short_hand_gaps or train_single_hand_mix) and not train_occlusion:
        raise ValueError("Specialized hand gaps require occlusion training.")
    if train_short_hand_gaps and train_single_hand_mix:
        raise ValueError("Choose either the short-only or mixed single-hand gaps.")
    _set_seed(seed)
    df = pd.read_parquet(dataset_path)
    vocabulary = MVP_CONCEPT_IDS if experimental_vocabulary is None else experimental_vocabulary
    if experimental_vocabulary is not None:
        if len(vocabulary) < 2 or len(set(vocabulary)) != len(vocabulary):
            raise ValueError("Experimental vocabulary requires at least two unique IDs.")
        for label, index in df[["concept_id", "class_index"]].drop_duplicates().itertuples(index=False):
            if not 0 <= index < len(vocabulary) or vocabulary[index] != label:
                raise ValueError("Dataset label/index does not match the experimental vocabulary.")

    train_df = df[df["split"] == "train"].copy()
    val_df = df[df["split"] == "val"].copy()
    test_df = df[df["split"] == "test"].copy()
    validate_no_person_leakage(train_df, val_df, test_df)

    x_train, y_train = _extract_split_tensors(train_df)
    x_val, y_val = _extract_split_tensors(val_df)
    x_test, y_test = _extract_split_tensors(test_df)

    train_loader = DataLoader(
        TensorDataset(torch.from_numpy(x_train), torch.from_numpy(y_train)),
        batch_size=batch_size,
        shuffle=True,
    )

    architectures = {"bigru": TemporalSignClassifier, "temporal-conv": TemporalConvSignClassifier}
    if architecture not in architectures:
        raise ValueError(f"Unknown architecture: {architecture}")
    model = architectures[architecture](FEATURES_PER_FRAME, len(vocabulary))
    optimizer = torch.optim.AdamW(model.parameters(), lr=learning_rate, weight_decay=1e-4)
    scheduler = torch.optim.lr_scheduler.CosineAnnealingLR(optimizer, T_max=max(1, epochs))
    weights = inverse_frequency_weights(y_train, len(vocabulary)) if balance_classes else None
    criterion = nn.CrossEntropyLoss(weight=weights)

    best_val_acc = -1.0
    best_state = {k: v.detach().clone() for k, v in model.state_dict().items()}

    x_val_t = torch.from_numpy(x_val)
    train_rng = np.random.default_rng(seed + 1)
    val_rng = np.random.default_rng(seed + 2)
    drift_rng = np.random.default_rng(seed + 3) if train_hand_drift else None
    val_occluded = [
        torch.from_numpy(mask_hands(x_val, val_rng, scenario)) for scenario in SCENARIOS
    ] if train_occlusion else []
    best_val_score = -1.0
    for _epoch in range(epochs):
        model.train()
        for xb, yb in train_loader:
            optimizer.zero_grad(set_to_none=True)
            body_only = pose_only_windows(xb) if train_pose_rejection else None
            if train_occlusion:
                batch = xb.numpy()
                augmented = (
                    mix_short_and_long_single_hand_gaps(batch, train_rng)
                    if train_single_hand_mix
                    else mix_training_occlusion(batch, train_rng, short_gaps_only=train_short_hand_gaps)
                )
                xb = torch.from_numpy(augmented)
            if drift_rng is not None:
                batch = xb.numpy()
                selected = drift_rng.random(len(batch)) < 0.50
                if np.any(selected):
                    batch = batch.copy()
                    batch[selected] = drift_hands(batch[selected], drift_rng, magnitude=0.055)
                    xb = torch.from_numpy(batch)
            logits = model(xb)
            loss = criterion(logits, yb)
            if body_only is not None:
                loss = loss + 0.35 * uniform_negative_loss(model(body_only))
            loss.backward()
            optimizer.step()
        scheduler.step()

        model.eval()
        with torch.no_grad():
            val_preds = model(x_val_t).argmax(dim=1).numpy()
            masked_val_acc = [
                accuracy_score(y_val, model(features).argmax(dim=1).numpy()) for features in val_occluded
            ]
        val_acc = float(accuracy_score(y_val, val_preds))
        score = float(np.mean([val_acc, *masked_val_acc])) if train_occlusion else val_acc
        if score >= best_val_score:
            best_val_score = score
            best_val_acc = val_acc
            best_state = {k: v.detach().clone() for k, v in model.state_dict().items()}

    model.load_state_dict(best_state)
    model.eval()

    with torch.no_grad():
        test_logits = model(torch.from_numpy(x_test)).numpy()
    test_preds = np.argmax(test_logits, axis=1)

    test_acc = float(accuracy_score(y_test, test_preds))
    macro_f1 = float(f1_score(y_test, test_preds, average="macro"))
    label_indices = list(range(len(vocabulary)))
    report = classification_report(
        y_test,
        test_preds,
        labels=label_indices,
        target_names=list(vocabulary),
        output_dict=True,
        zero_division=0,
    )
    cm = confusion_matrix(y_test, test_preds, labels=label_indices).tolist()

    max_diff = export_verified_onnx(model, onnx_output)

    ort_sess = ort.InferenceSession(str(onnx_output), providers=["CPUExecutionProvider"])
    ort_test_logits = ort_sess.run(["logits"], {"landmarks": x_test})[0]
    ort_test_acc = float(accuracy_score(y_test, np.argmax(ort_test_logits, axis=1)))

    labels_output.parent.mkdir(parents=True, exist_ok=True)
    labels_output.write_text(
        json.dumps({"conceptIds": list(vocabulary), **({"experimental": True} if experimental_vocabulary is not None else {})}, indent=2) + "\n",
        encoding="utf-8",
    )

    per_class_accuracy = {
        concept_id: {
            "precision": round(float(report[concept_id]["precision"]), 4),
            "recall": round(float(report[concept_id]["recall"]), 4),
            "f1": round(float(report[concept_id]["f1-score"]), 4),
            "support": int(report[concept_id]["support"]),
        }
        for concept_id in vocabulary
    }

    metrics = {
        "language": str(df["language"].iloc[0]),
        "datasetSource": dataset_source,
        "architecture": architecture,
        "trainOcclusion": train_occlusion,
        "trainPoseRejection": train_pose_rejection,
        "balanceClasses": balance_classes,
        "trainHandDrift": train_hand_drift,
        "trainShortHandGaps": train_short_hand_gaps,
        "trainSingleHandMix": train_single_hand_mix,
        "checkpointValidationScore": round(best_val_score, 4),
        "classesWithTrainSamples": int(train_df["class_index"].nunique()),
        "classesWithTestSamples": int(test_df["class_index"].nunique()),
        "sequenceLength": SEQUENCE_LENGTH,
        "featuresPerFrame": FEATURES_PER_FRAME,
        "trainRows": int(len(train_df)),
        "valRows": int(len(val_df)),
        "testRows": int(len(test_df)),
        "trainSigners": sorted(train_df["signer_id"].astype(str).unique().tolist()),
        "valSigners": sorted(val_df["signer_id"].astype(str).unique().tolist()),
        "testSigners": sorted(test_df["signer_id"].astype(str).unique().tolist()),
        "bestValAccuracy": round(best_val_acc, 4),
        "testAccuracyUnseenSigners": round(test_acc, 4),
        "ortTestAccuracy": round(ort_test_acc, 4),
        "macroF1": round(macro_f1, 4),
        "onnxPyTorchMaxAbsDiff": max_diff,
        "onnxFileSizeBytes": int(onnx_output.stat().st_size),
        "perClassMetrics": per_class_accuracy,
        "confusionMatrix": cm,
    }

    metrics_output.parent.mkdir(parents=True, exist_ok=True)
    metrics_output.write_text(json.dumps(metrics, indent=2) + "\n", encoding="utf-8")

    if tiny_fixture_output is not None:
        tiny_model = TinyTestSignClassifier(FEATURES_PER_FRAME, len(MVP_CONCEPT_IDS))
        _ = export_verified_onnx(tiny_model, tiny_fixture_output)

    return metrics


def parse_args(argv: Iterable[str] | None = None) -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Train temporal sign classifier and export ONNX")
    parser.add_argument("--dataset", type=Path, required=True)
    parser.add_argument("--output", type=Path, required=True)
    parser.add_argument("--labels-output", type=Path, required=True)
    parser.add_argument("--metrics-output", type=Path, required=True)
    parser.add_argument("--tiny-fixture", type=Path, default=None)
    parser.add_argument("--epochs", type=int, default=18)
    parser.add_argument("--batch-size", type=int, default=64)
    parser.add_argument("--lr", type=float, default=1.5e-3)
    parser.add_argument("--seed", type=int, default=42)
    parser.add_argument("--architecture", choices=("bigru", "temporal-conv"), default="bigru")
    parser.add_argument("--dataset-source", default="unknown", help="Document the actual source of the dataset.")
    parser.add_argument("--train-occlusion", action="store_true", help="Train with simulated missing hands.")
    parser.add_argument("--train-pose-rejection", action="store_true", help="Train low confidence on synthetic windows with both hands missing.")
    parser.add_argument("--minimum-test-accuracy", type=float, default=0.85,
                        help="CLI acceptance threshold; use 0 only for reporting exploratory experiments.")
    parser.add_argument("--cpu-threads", type=int, default=None, help="Limit PyTorch CPU threads.")
    return parser.parse_args(list(argv) if argv is not None else None)


def main(argv: Iterable[str] | None = None) -> int:
    args = parse_args(argv)
    if not 0 <= args.minimum_test_accuracy <= 1:
        raise SystemExit("--minimum-test-accuracy must be between 0 and 1.")
    if args.cpu_threads is not None:
        if args.cpu_threads < 1:
            raise SystemExit("--cpu-threads must be positive.")
        torch.set_num_threads(args.cpu_threads)
    metrics = train_and_export(
        dataset_path=args.dataset,
        onnx_output=args.output,
        labels_output=args.labels_output,
        metrics_output=args.metrics_output,
        epochs=args.epochs,
        batch_size=args.batch_size,
        learning_rate=args.lr,
        seed=args.seed,
        tiny_fixture_output=args.tiny_fixture,
        architecture=args.architecture,
        dataset_source=args.dataset_source,
        train_occlusion=args.train_occlusion,
        train_pose_rejection=args.train_pose_rejection,
    )
    print(
        json.dumps(
            {
                "language": metrics["language"],
                "testAccuracyUnseenSigners": metrics["testAccuracyUnseenSigners"],
                "ortTestAccuracy": metrics["ortTestAccuracy"],
                "macroF1": metrics["macroF1"],
                "onnxPyTorchMaxAbsDiff": metrics["onnxPyTorchMaxAbsDiff"],
                "onnxFileSizeBytes": metrics["onnxFileSizeBytes"],
            }
        )
    )
    if float(metrics["testAccuracyUnseenSigners"]) < args.minimum_test_accuracy:
        raise SystemExit(
            f"Unseen-signer accuracy {metrics['testAccuracyUnseenSigners']} fell below {args.minimum_test_accuracy:g} acceptance bar."
        )
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
