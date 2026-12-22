export interface HolisticFramePayload {
  sessionId: string;
  timestampMs: number;
  sourceLanguage: string;
  isMirrored: boolean;
  poseWorldLandmarks: number[];
  leftHandWorldLandmarks: number[];
  rightHandWorldLandmarks: number[];
  faceBlendshapes: number[];
}

/** Image-space points used only to draw the local camera preview. */
export interface HandImageLandmarks {
  left: readonly { x: number; y: number }[];
  right: readonly { x: number; y: number }[];
}

export interface HolisticEchoDto {
  sessionId: string;
  clientTimestampMs: number;
  serverTimestampMs: number;
  frameSequence: number;
  hasLeftHand: boolean;
  leftHandWorldLandmarks: number[];
  faceBlendshapes: number[];
}

export interface UnifiedTranslationResult {
  sessionId: string;
  timestampMs: number;
  conceptId: string;
  provisionalGloss: string;
  refinedSentence: string | null;
  sourceLanguage: string;
  targetLanguage: string;
  directionalVector: string | null;
  confidence: number;
  isFinal: boolean;
  sequenceId?: number;
  tokenCount?: number;
  sentenceTokens?:
    | readonly {
        conceptId: string;
        gloss: string;
        directionalVector: string;
        facialExpressionHint: string | null;
      }[]
    | null;
  isLowConfidence?: boolean;
  recognitionSource?: 'personal-local';
}

export type WorkerOutboundMessage =
  | {
      type: 'READY';
      delegate: 'GPU' | 'CPU';
      initTimeMs: number;
      warmUpMs: number;
    }
  | {
      type: 'INIT_ERROR';
      error: string;
    }
  | {
      type: 'RESULT';
      payload: HolisticFramePayload;
      detectMs: number;
      handImageLandmarks?: HandImageLandmarks;
    }
  | {
      type: 'DETECT_ERROR';
      error: string;
    };

export type WorkerInboundMessage =
  | {
      type: 'INIT';
    }
  | {
      type: 'FRAME';
      bitmap: ImageBitmap;
      includeHandImageLandmarks?: boolean;
      timestampMs: number;
      sessionId: string;
      sourceLanguage: string;
      isMirrored: boolean;
    };

export interface SkeletonTelemetry {
  workerStatus: string;
  workerDelegate: 'GPU' | 'CPU' | 'N/A';
  workerFps: number;
  avatarFps: number;
  lastRttMs: number;
  p50RttMs: number;
  p95RttMs: number;
  framesReceivedByAvatar: number;
  hasLeftHand: boolean;
}
