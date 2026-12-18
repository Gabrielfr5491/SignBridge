"""Train on real, segmented Libras observations. Never touches production ONNX."""

from pathlib import Path
import json, re, zipfile
import numpy as np
from sklearn.linear_model import RidgeClassifier
from sklearn.metrics import f1_score, confusion_matrix
from sklearn.model_selection import LeaveOneGroupOut
from sklearn.preprocessing import StandardScaler


def summarize(x):
    return np.concatenate(
        [x.mean(0), x.std(0), x.min(0), x.max(0), np.abs(np.diff(x, axis=0)).mean(0)]
    )


def signs(frames):
    rows = []
    for raw in frames:
        p = raw[:225].reshape(-1, 3)
        width = np.linalg.norm(p[11] - p[12])
        if width < 0.05:
            continue
        arm = (p[13:17] - (p[11] + p[12]) / 2) / width
        hand = []
        for start in (33, 54):
            h = p[start : start + 21]
            scale = np.linalg.norm(h[9] - h[0])
            if scale < 0.01:
                hand.extend([0.0] * 16)
            else:
                hand.extend([1.0, *((h[[4, 8, 12, 16, 20]] - h[0]) / scale).flatten()])
        if hand[0] or hand[16]:
            rows.append(np.r_[arm.flatten(), hand])
    if len(rows) < 3:
        return None
    x = np.clip(rows, -4, 4)
    x = x[np.floor(np.linspace(0, len(x) - 1, 16) + 0.5).astype(int)]
    return summarize(x)


def face_segments():
    with zipfile.ZipFile("data/face.zip") as z:
        for n in sorted(z.namelist()):
            if not n.startswith("gram") or not n.endswith("_datapoints.txt"):
                continue
            name = Path(n).stem
            y = np.loadtxt(
                z.open(
                    n.replace("datapoints", "targets").replace("a_doubt_", "a_doubts_")
                )
            )
            points = np.loadtxt(z.open(n), skiprows=1)[:, 1:].reshape(len(y), 100, 3)
            # Preserve head motion, remove offset and recording scale using the first frame.
            left = points[:, :8].mean(1)
            right = points[:, 8:16].mean(1)
            center = (left + right) / 2
            width = np.linalg.norm(left[:, :2] - right[:, :2], axis=1).clip(min=1)
            parts = [(center - center[0]) / [width[0], width[0], 100]]
            for a, b in [
                (0, 8),
                (8, 16),
                (16, 26),
                (26, 36),
                (36, 48),
                (48, 68),
                (89, 90),
            ]:
                region = points[:, a:b]
                displacement = region.mean(1) - center
                parts.extend(
                    [
                        displacement[:, :2] / width[:, None],
                        displacement[:, 2:] / 100,
                        region[:, :, :2].std(1) / width[:, None],
                    ]
                )
            x = np.hstack(parts)
            edges = np.flatnonzero(np.diff(np.r_[0, y, 0])).reshape(-1, 2)
            for a, b in edges:
                if b - a >= 4:
                    yield (
                        summarize(x[a:b] - x[max(0, a - 4) : a + 1].mean(0)),
                        name[2:-11],
                        name[0],
                    )


def fit(x, y):
    scale = StandardScaler().fit(x)
    model = RidgeClassifier(alpha=100, class_weight="balanced").fit(
        scale.transform(x), y
    )
    w = model.coef_ / scale.scale_
    b = model.intercept_ - w @ scale.mean_
    return dict(
        labels=model.classes_.tolist(),
        weights=w.round(8).tolist(),
        bias=b.round(8).tolist(),
    )


def evaluate(samples, key):
    x, y, people = map(np.array, zip(*samples))
    assert np.isfinite(x).all()
    pred = np.empty_like(y)
    margins = np.zeros(len(y))
    for tr, te in LeaveOneGroupOut().split(x, y, people):
        assert not set(people[tr]) & set(people[te])
        model = fit(x[tr], y[tr])
        scores = x[te] @ np.array(model["weights"]).T + model["bias"]
        pred[te] = np.array(model["labels"])[scores.argmax(1)]
        margins[te] = np.diff(np.sort(scores, axis=1)[:, -2:], axis=1).ravel()
    final = fit(x, y)
    report = dict(
        total=len(y),
        correct=int(sum(pred == y)),
        accuracy=float(np.mean(y == pred)),
        macro_f1=float(f1_score(y, pred, average="macro")),
        by_signer={
            p: float(np.mean(pred[people == p] == y[people == p]))
            for p in np.unique(people)
        },
        labels=final["labels"],
        confusion=confusion_matrix(y, pred).tolist(),
    )
    if key == "signs":
        mask = margins >= 0.25
        report["margin_025"] = {
            "accepted": int(sum(mask)),
            "correct": int(sum((pred == y) & mask)),
        }
    print(key, {k: v for k, v in report.items() if k != "confusion"})
    Path(key + ".json").write_text(json.dumps(final, separators=(",", ":")) + "\n")
    return report


if __name__ == "__main__":
    report = {"face": evaluate(list(face_segments()), "face")}
    paths = sorted(Path("data/points").glob("*.npz"))
    if len(paths) != 320:
        raise SystemExit(f"{len(paths)}/320 extracted, refusing incomplete training")
    observations = []
    skipped = []
    for p in paths:
        label, signer = re.fullmatch(r"\d\d(.+)Sinalizador(\d+)-\d+", p.stem).groups()
        vector = signs(np.load(p)["frames"])
        if vector is None:
            skipped.append(p.name)
        else:
            observations.append((vector, label, signer))
    report["signs"] = evaluate(observations, "signs")
    report["excluded"] = skipped
    Path("evaluation.json").write_text(json.dumps(report, indent=2) + "\n")
    Path("sign-weights.ts").write_text(
        "// Generated by tools/real_libras/train.py\n// prettier-ignore\nexport const signModel = "
        + Path("signs.json").read_text().strip()
        + ";\n"
    )
