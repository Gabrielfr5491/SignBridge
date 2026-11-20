#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
AVATAR_DIR="$ROOT_DIR/frontend/public/assets/avatars"
MEDIAPIPE_DIR="$ROOT_DIR/frontend/public/assets/mediapipe"

mkdir -p "$AVATAR_DIR" "$MEDIAPIPE_DIR"

echo "Downloading base avatar (brunette-t.glb, CC BY-NC 4.0)..."
curl -fL "https://raw.githubusercontent.com/met4citizen/TalkingHead/main/avatars/brunette-t.glb" \
  -o "$AVATAR_DIR/brunette-t.glb"

echo "Downloading MediaPipe HolisticLandmarker task..."
curl -fL "https://storage.googleapis.com/mediapipe-models/holistic_landmarker/holistic_landmarker/float16/latest/holistic_landmarker.task" \
  -o "$MEDIAPIPE_DIR/holistic_landmarker.task"

echo "Assets ready under frontend/public/assets/."

