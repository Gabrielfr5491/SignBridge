#!/usr/bin/env bash
set -euo pipefail

ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"

mkdir -p "$ROOT_DIR/spike-b-avatar/assets"
mkdir -p "$ROOT_DIR/spike-a-mediapipe-worker/models"

echo "Downloading Spike B base avatar (brunette-t.glb, CC BY-NC 4.0)..."
curl -fL "https://raw.githubusercontent.com/met4citizen/TalkingHead/main/avatars/brunette-t.glb" \
  -o "$ROOT_DIR/spike-b-avatar/assets/brunette-t.glb"

echo "Downloading Spike A MediaPipe HolisticLandmarker model..."
curl -fL "https://storage.googleapis.com/mediapipe-models/holistic_landmarker/holistic_landmarker/float16/latest/holistic_landmarker.task" \
  -o "$ROOT_DIR/spike-a-mediapipe-worker/models/holistic_landmarker.task"

echo "Done."
