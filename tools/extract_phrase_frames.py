"""Offline conversion for authorized local clips. Mirrors frontend phraseFrame."""
import argparse
from pathlib import Path

import numpy as np


def xyz(points):
    return np.array([(p.x, p.y, p.z) for p in points])


def phrase_frame(result):
    pose = xyz(result.pose_world_landmarks)
    if len(pose) < 17:
        return None
    width = np.linalg.norm(pose[11] - pose[12])
    if not width > 0.01:
        return None
    row = ((pose[13:17] - pose[11:13].mean(axis=0)) / width).flatten().tolist()
    visible = False
    for points in (result.left_hand_world_landmarks, result.right_hand_world_landmarks):
        hand = xyz(points)
        scale = np.linalg.norm(hand[9] - hand[0]) if len(hand) >= 21 else 0
        if scale > 0.001:
            visible = True
            row.append(1)
            row.extend((0.35 * (hand[1:21] - hand[0]) / scale).flatten())
        else:
            row.extend([0] * 61)
    face = [item.score for item in (result.face_blendshapes or [])]
    row.extend(0.25 * x if np.isfinite(x) else 0 for x in (face + [0] * 52)[:52])
    return np.asarray(row, dtype=np.float32) if visible and np.isfinite(row).all() else None


def extract(path, task):
    import cv2
    import mediapipe as mp

    vision = mp.tasks.vision
    options = vision.HolisticLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(model_asset_path=str(task)),
        running_mode=vision.RunningMode.VIDEO, output_face_blendshapes=True)
    cap = cv2.VideoCapture(str(path))
    frames = []
    try:
        fps = cap.get(cv2.CAP_PROP_FPS)
        if not cap.isOpened() or not fps > 0:
            raise ValueError(f"Cannot open {path}")
        with vision.HolisticLandmarker.create_from_options(options) as detector:
            i = 0
            while cap.grab():
                i += 1
                if (i - 1) % max(1, round(fps / 10)):
                    continue
                ok, image = cap.retrieve()
                if not ok:
                    raise ValueError(f"Cannot decode {path}")
                scale = min(1, 640 / max(image.shape[:2]))
                image = cv2.resize(image, None, fx=scale, fy=scale)
                rgb = cv2.cvtColor(image, cv2.COLOR_BGR2RGB)
                frame = mp.Image(image_format=mp.ImageFormat.SRGB, data=rgb)
                row = phrase_frame(detector.detect_for_video(frame, round(1000 * (i - 1) / fps)))
                if row is not None:
                    frames.append(row)
    finally:
        cap.release()
    if len(frames) < 8:
        raise ValueError(f"Too few tracked frames in {path}")
    return np.stack(frames)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("task", type=Path)
    parser.add_argument("videos", nargs="+", type=Path)
    args = parser.parse_args()
    for video in args.videos:
        np.save(video.with_suffix(".npy"), extract(video, args.task))
