export interface TrainingFrameInput {
  timestampMs: number;
  poseWorldLandmarks: number[];
  leftHandWorldLandmarks: number[];
  rightHandWorldLandmarks: number[];
  faceBlendshapes: number[];
}

export interface TrainingSampleUploadRequest {
  participantId: string;
  conceptId: string;
  locale: string;
  consentAccepted: boolean;
  consentVersion: string;
  frames: readonly TrainingFrameInput[];
}

export interface TrainingSampleResponse {
  sampleId: string;
  participantId: string;
  conceptId: string;
  locale: string;
  frameCount: number;
  durationSeconds: number;
  glbValid: boolean;
  landmarksOnly: boolean;
  clipUrl: string;
  datasetFilePath: string;
  recordedAtUtc: string;
}

export interface TrainingSampleSummary {
  sampleId: string;
  participantId: string;
  conceptId: string;
  locale: string;
  frameCount: number;
  durationSeconds: number;
  clipUrl: string;
  recordedAtUtc: string;
}

export interface DeleteParticipantDataResponse {
  participantId: string;
  deletedSamples: number;
  deletedClips: number;
}

export interface TrainingConceptOption {
  conceptId: string;
  category: string;
  librasGloss: string;
  aslGloss: string;
}

export interface TrainingCatalogResponse {
  concepts: readonly TrainingConceptOption[];
  locales: readonly string[];
}

export interface TutorReferenceResponse {
  conceptId: string;
  leftHanded: boolean;
  handWorldLandmarks: readonly number[];
  locale?: string;
  variantStatus?: string;
  provenanceNote?: string;
}

export interface TutorEvaluateRequest {
  conceptId: string;
  studentHandWorldLandmarks: readonly number[];
  isLeftHand: boolean;
  mirrorTargetForLeftHanded: boolean;
  targetHandWorldLandmarks?: readonly number[];
  locale?: string;
}

export interface TutorJointFeedback {
  jointName: string;
  fingerName: string;
  phalanxIndex: number;
  angularErrorDegrees: number;
  band: 'Green' | 'Amber' | 'Red' | string;
  colorHex: string;
  hint: string | null;
}

export interface TutorEvaluateResponse {
  conceptId: string;
  mirrorTargetForLeftHanded: boolean;
  overallBand: 'Green' | 'Amber' | 'Red' | string;
  overallColorHex: string;
  averageErrorDegrees: number;
  maxErrorDegrees: number;
  worstJointName: string;
  serverEvaluationMs: number;
  joints: readonly TutorJointFeedback[];
  redHints: readonly string[];
  humanSummary?: string;
  primaryFingerToAdjust?: string | null;
  primaryFingerLabelPt?: string | null;
  primaryInstructionPt?: string | null;
  variantStatus?: string;
  provenanceNote?: string;
}

export const TUTOR_PALETTE = {
  GREEN: '#10B981',
  AMBER: '#F59E0B',
  RED: '#EF4444',
} as const;

export const HAND_CONNECTIONS: readonly (readonly [number, number])[] = [
  [0, 1],
  [1, 2],
  [2, 3],
  [3, 4],
  [0, 5],
  [5, 6],
  [6, 7],
  [7, 8],
  [0, 9],
  [9, 10],
  [10, 11],
  [11, 12],
  [0, 13],
  [13, 14],
  [14, 15],
  [15, 16],
  [0, 17],
  [17, 18],
  [18, 19],
  [19, 20],
  [5, 9],
  [9, 13],
  [13, 17],
];

export function displaceIndexFinger(landmarks63: readonly number[], angleDeg: number): number[] {
  const copy = [...landmarks63];
  if (copy.length < 63) {
    return copy;
  }

  const mcpOffset = 5 * 3;
  const ox = copy[mcpOffset] ?? 0;
  const oy = copy[mcpOffset + 1] ?? 0;
  const oz = copy[mcpOffset + 2] ?? 0;

  const rad = (angleDeg * Math.PI) / 180;
  const cos = Math.cos(rad);
  const sin = Math.sin(rad);

  for (let joint = 6; joint <= 8; joint++) {
    const idx = joint * 3;
    const dx = (copy[idx] ?? 0) - ox;
    const dy = (copy[idx + 1] ?? 0) - oy;
    const dz = (copy[idx + 2] ?? 0) - oz;

    copy[idx] = ox + dx;
    copy[idx + 1] = oy + dy * cos - dz * sin;
    copy[idx + 2] = oz + dy * sin + dz * cos;
  }

  return copy;
}

export function buildSyntheticStudioFrames(
  count = 90,
  referenceHand63?: readonly number[],
): TrainingFrameInput[] {
  const frames: TrainingFrameInput[] = [];
  const startMs = Date.now();

  for (let i = 0; i < count; i++) {
    const t = i / Math.max(1, count - 1);
    const lift = Math.sin(Math.PI * t);

    const pose = new Array<number>(33 * 3).fill(0);
    pose[11 * 3 + 0] = -0.2;
    pose[12 * 3 + 0] = 0.2;
    pose[13 * 3 + 0] = -0.26;
    pose[13 * 3 + 1] = 0.28;
    pose[14 * 3 + 0] = 0.26;
    pose[14 * 3 + 1] = 0.28 - 0.08 * lift;
    pose[15 * 3 + 0] = -0.2;
    pose[15 * 3 + 1] = 0.4;
    pose[16 * 3 + 0] = 0.2;
    pose[16 * 3 + 1] = 0.15 - 0.25 * lift;
    pose[16 * 3 + 2] = -0.22 - 0.15 * lift;

    const rightHand =
      referenceHand63 && referenceHand63.length >= 63
        ? [...referenceHand63]
        : new Array<number>(21 * 3).fill(0);

    if (!referenceHand63 || referenceHand63.length < 63) {
      rightHand[0] = pose[16 * 3 + 0];
      rightHand[1] = pose[16 * 3 + 1];
      rightHand[2] = pose[16 * 3 + 2];
      for (let f = 0; f < 5; f++) {
        const xOff = (f - 2) * 0.018;
        for (let j = 0; j < 4; j++) {
          const idx = (1 + f * 4 + j) * 3;
          rightHand[idx + 0] = rightHand[0] + xOff;
          rightHand[idx + 1] = rightHand[1] - 0.045 * (j + 1);
          rightHand[idx + 2] = rightHand[2] - 0.01 * lift * j;
        }
      }
    }

    frames.push({
      timestampMs: startMs + i * 33,
      poseWorldLandmarks: pose,
      leftHandWorldLandmarks: [],
      rightHandWorldLandmarks: rightHand,
      faceBlendshapes: new Array<number>(52).fill(0),
    });
  }

  return frames;
}
