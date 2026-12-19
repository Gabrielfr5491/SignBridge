/// <reference lib="webworker" />

import { FilesetResolver, HolisticLandmarker, Landmark } from '@mediapipe/tasks-vision';
import { ARKIT_52_BLENDSHAPES, ARKIT_INDEX_BY_NAME } from '../contracts/arkit-blendshapes';
import {
  HolisticFramePayload,
  WorkerInboundMessage,
  WorkerOutboundMessage,
} from '../contracts/holistic.contracts';

let landmarker: HolisticLandmarker | null = null;

function postOutbound(message: WorkerOutboundMessage): void {
  self.postMessage(message);
}

function flattenLandmarks(landmarks: Landmark[] | undefined): number[] {
  if (!landmarks || landmarks.length === 0) {
    return [];
  }

  const out = new Array<number>(landmarks.length * 3);
  for (let i = 0; i < landmarks.length; i++) {
    const lm = landmarks[i];
    const base = i * 3;
    out[base] = lm?.x ?? 0;
    out[base + 1] = lm?.y ?? 0;
    out[base + 2] = lm?.z ?? 0;
  }
  return out;
}

function mapBlendshapes(
  categories: readonly { categoryName: string; score: number }[] | undefined,
): number[] {
  if (!categories || categories.length === 0) {
    return [];
  }

  const ordered = new Array<number>(ARKIT_52_BLENDSHAPES.length).fill(0);
  for (const category of categories) {
    const idx = ARKIT_INDEX_BY_NAME.get(category.categoryName);
    if (idx !== undefined) {
      ordered[idx] = category.score;
    }
  }
  return ordered;
}

function detectPreferredDelegate(): 'GPU' | 'CPU' {
  if (typeof OffscreenCanvas === 'undefined') {
    return 'CPU';
  }

  try {
    const probe = new OffscreenCanvas(1, 1);
    const gl = probe.getContext('webgl2');
    if (!gl) {
      return 'CPU';
    }

    const debugExt = gl.getExtension('WEBGL_debug_renderer_info');
    const rawRenderer: unknown = debugExt
      ? gl.getParameter(debugExt.UNMASKED_RENDERER_WEBGL)
      : gl.getParameter(gl.RENDERER);
    const rendererName = typeof rawRenderer === 'string' ? rawRenderer : '';

    if (/swiftshader|llvmpipe|software|basic render/i.test(rendererName)) {
      return 'CPU';
    }
    return 'GPU';
  } catch {
    return 'CPU';
  }
}

async function initializeLandmarker(): Promise<void> {
  const t0 = performance.now();
  const wasmFileset = await FilesetResolver.forVisionTasks('/assets/mediapipe/wasm', true);
  const modelAssetPath = '/assets/mediapipe/holistic_landmarker.task';

  let activeDelegate: 'GPU' | 'CPU' = detectPreferredDelegate();
  try {
    landmarker = await HolisticLandmarker.createFromOptions(wasmFileset, {
      baseOptions: { modelAssetPath, delegate: activeDelegate },
      runningMode: 'VIDEO',
      outputFaceBlendshapes: true,
    });
  } catch {
    activeDelegate = 'CPU';
    landmarker = await HolisticLandmarker.createFromOptions(wasmFileset, {
      baseOptions: { modelAssetPath, delegate: 'CPU' },
      runningMode: 'VIDEO',
      outputFaceBlendshapes: true,
    });
  }

  const initTimeMs = performance.now() - t0;

  postOutbound({
    type: 'READY',
    delegate: activeDelegate,
    initTimeMs: Number(initTimeMs.toFixed(2)),
    warmUpMs: 0,
  });
}

self.addEventListener('message', (event: MessageEvent<WorkerInboundMessage>) => {
  const msg = event.data;
  if (msg.type === 'INIT') {
    initializeLandmarker().catch((err: unknown) => {
      postOutbound({
        type: 'INIT_ERROR',
        error: err instanceof Error ? err.message : String(err),
      });
    });
    return;
  }

  if (msg.type === 'FRAME') {
    const { bitmap, timestampMs, sessionId, sourceLanguage, isMirrored } = msg;
    if (!landmarker) {
      bitmap.close();
      return;
    }

    const t0 = performance.now();
    try {
      const result = landmarker.detectForVideo(bitmap, timestampMs);
      const detectMs = performance.now() - t0;

      const payload: HolisticFramePayload = {
        sessionId,
        timestampMs: Math.round(timestampMs),
        sourceLanguage,
        isMirrored,
        poseWorldLandmarks: flattenLandmarks(result.poseWorldLandmarks?.[0]),
        leftHandWorldLandmarks: flattenLandmarks(result.leftHandWorldLandmarks?.[0]),
        rightHandWorldLandmarks: flattenLandmarks(result.rightHandWorldLandmarks?.[0]),
        faceBlendshapes: mapBlendshapes(result.faceBlendshapes?.[0]?.categories),
      };

      postOutbound({
        type: 'RESULT',
        payload,
        detectMs: Number(detectMs.toFixed(2)),
        ...(msg.includeHandImageLandmarks && {
          handImageLandmarks: {
            left: (result.leftHandLandmarks?.[0] ?? []).map(({ x, y }) => ({ x, y })),
            right: (result.rightHandLandmarks?.[0] ?? []).map(({ x, y }) => ({ x, y })),
          },
        }),
      });
    } catch (err: unknown) {
      postOutbound({
        type: 'DETECT_ERROR',
        error: err instanceof Error ? err.message : String(err),
      });
    } finally {
      bitmap.close();
    }
  }
});
