import { FilesetResolver, HolisticLandmarker } from '/node_modules/@mediapipe/tasks-vision/vision_bundle.mjs';

let landmarker = null;
let activeDelegate = null;

async function init(requestedDelegate) {
  const t0 = performance.now();
  const wasmFileset = await FilesetResolver.forVisionTasks(
    '/node_modules/@mediapipe/tasks-vision/wasm',
    true
  );

  const modelAssetPath = '/spike-a-mediapipe-worker/models/holistic_landmarker.task';

  landmarker = await HolisticLandmarker.createFromOptions(wasmFileset, {
    baseOptions: {
      modelAssetPath,
      delegate: requestedDelegate,
    },
    runningMode: 'VIDEO',
    outputFaceBlendshapes: true,
  });
  activeDelegate = requestedDelegate;

  const initTimeMs = performance.now() - t0;
  self.postMessage({
    type: 'READY',
    activeDelegate,
    initTimeMs: Number(initTimeMs.toFixed(2)),
    hasOffscreenCanvas: typeof OffscreenCanvas !== 'undefined',
  });
}

self.onmessage = (event) => {
  const { type, delegate, bitmap, timestampMs, frameIndex } = event.data;
  if (type === 'INIT') {
    init(delegate ?? 'GPU').catch((err) => {
      self.postMessage({
        type: 'INIT_ERROR',
        error: err instanceof Error ? `${err.name}: ${err.message}` : String(err),
      });
    });
    return;
  }

  if (type !== 'FRAME') return;

  if (!landmarker) {
    bitmap?.close();
    return;
  }

  const t0 = performance.now();
  try {
    const result = landmarker.detectForVideo(bitmap, timestampMs);
    const detectMs = performance.now() - t0;

    self.postMessage({
      type: 'RESULT',
      frameIndex,
      detectMs,
      counts: {
        poseLandmarks: result.poseLandmarks?.[0]?.length ?? 0,
        poseWorldLandmarks: result.poseWorldLandmarks?.[0]?.length ?? 0,
        leftHandLandmarks: result.leftHandLandmarks?.[0]?.length ?? 0,
        leftHandWorldLandmarks: result.leftHandWorldLandmarks?.[0]?.length ?? 0,
        rightHandLandmarks: result.rightHandLandmarks?.[0]?.length ?? 0,
        rightHandWorldLandmarks: result.rightHandWorldLandmarks?.[0]?.length ?? 0,
        faceLandmarks: result.faceLandmarks?.[0]?.length ?? 0,
        faceBlendshapes: result.faceBlendshapes?.[0]?.categories?.length ?? 0,
      },
    });
  } catch (err) {
    self.postMessage({
      type: 'DETECT_ERROR',
      frameIndex,
      error: err instanceof Error ? `${err.name}: ${err.message}` : String(err),
    });
  } finally {
    bitmap?.close();
  }
};
