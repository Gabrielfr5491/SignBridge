import { HolisticFramePayload } from '../contracts/holistic.contracts';

/** A camera result for tests. Wrist height in metres: negative is above the hips, as in MediaPipe. */
export function payload(wrist: number, hands = true): HolisticFramePayload {
  const pose = new Array<number>(99).fill(0);
  pose[11 * 3] = 0.2;
  pose[12 * 3] = -0.2;
  pose[11 * 3 + 1] = pose[12 * 3 + 1] = -0.5;
  pose[13 * 3 + 1] = pose[14 * 3 + 1] = -0.25;
  pose[15 * 3 + 1] = pose[16 * 3 + 1] = wrist;
  const hand = Array.from({ length: 63 }, (_, i) => 0.01 + i / 1000);
  return {
    sessionId: 't',
    timestampMs: 0,
    sourceLanguage: 'LIBRAS-BR',
    isMirrored: true,
    poseWorldLandmarks: pose,
    leftHandWorldLandmarks: [],
    rightHandWorldLandmarks: hands ? hand : [],
    faceBlendshapes: new Array<number>(52).fill(0.5),
  };
}
export const handsDown = payload(0, false);
export const handsUp = payload(-0.4);
