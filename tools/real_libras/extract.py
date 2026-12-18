"""Extract 24 chronological samples per isolated sign. One independent tracker per video."""

from pathlib import Path
from concurrent.futures import ProcessPoolExecutor
import numpy as np
import cv2
import mediapipe as mp
from mediapipe.tasks.python import vision
from mediapipe.tasks.python.vision import holistic_landmarker as hol
from types import SimpleNamespace


# In MediaPipe 0.10.21 the stock reader aborts on empty hand packets.
def read_result(packets):
    def read(key, field="landmark"):
        packet = packets.get(key)
        if packet is None or packet.is_empty():
            return []
        return list(getattr(hol.packet_getter.get_proto(packet), field))

    return SimpleNamespace(
        pose_world_landmarks=read(hol._POSE_WORLD_LANDMARKS_STREAM_NAME),
        left_hand_world_landmarks=read(hol._LEFT_HAND_WORLD_LANDMARKS_STREAM_NAME),
        right_hand_world_landmarks=read(hol._RIGHT_HAND_WORLD_LANDMARKS_STREAM_NAME),
        face_blendshapes=read(hol._FACE_BLENDSHAPES_STREAM_NAME, "classification"),
    )


def xyz(points, n):
    return (
        np.array([[p.x, p.y, p.z] for p in points], dtype=np.float32)
        if len(points) == n
        else np.zeros((n, 3), np.float32)
    )


def extract(path):
    output = Path("data/points") / (path.stem + ".npz")
    if output.exists():
        return
    hol._build_landmarker_result = read_result
    cv2.setNumThreads(1)
    cap = cv2.VideoCapture(str(path), cv2.CAP_FFMPEG, [cv2.CAP_PROP_N_THREADS, 1])
    total = int(cap.get(cv2.CAP_PROP_FRAME_COUNT))
    fps = cap.get(cv2.CAP_PROP_FPS)
    if total < 24 or fps <= 0:
        raise ValueError(path)
    indices = set(np.linspace(0, total - 1, 24).round().astype(int))
    frames = []
    options = vision.HolisticLandmarkerOptions(
        base_options=mp.tasks.BaseOptions(model_asset_path="data/holistic.task"),
        running_mode=vision.RunningMode.VIDEO,
        output_face_blendshapes=True,
    )
    with vision.HolisticLandmarker.create_from_options(options) as detector:
        for i in range(total):
            if not cap.grab():
                break
            if i not in indices:
                continue
            ok, frame = cap.retrieve()
            if not ok:
                break
            frame = cv2.resize(
                frame,
                (640, round(frame.shape[0] * 640 / frame.shape[1])),
                interpolation=cv2.INTER_AREA,
            )
            image = mp.Image(
                image_format=mp.ImageFormat.SRGB,
                data=cv2.cvtColor(frame, cv2.COLOR_BGR2RGB),
            )
            r = detector.detect_for_video(image, round(i * 1000 / fps))
            parts = [
                xyz(r.pose_world_landmarks, 33),
                xyz(r.left_hand_world_landmarks, 21),
                xyz(r.right_hand_world_landmarks, 21),
            ]
            face = (
                [a.score for a in r.face_blendshapes]
                if r.face_blendshapes
                else [0] * 52
            )
            frames.append(np.r_[np.vstack(parts).flatten(), face])
    cap.release()
    if len(frames) != 24:
        raise ValueError(path)
    np.savez_compressed(output, frames=np.asarray(frames, np.float32))
    print(output.name, flush=True)


if __name__ == "__main__":
    Path("data/points").mkdir(exist_ok=True)
    with ProcessPoolExecutor(3) as pool:
        list(pool.map(extract, sorted(Path("data/videos").glob("*.mp4"))))
