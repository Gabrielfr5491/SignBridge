import { ARKIT_52_BLENDSHAPES, ARKIT_INDEX_BY_NAME } from '../contracts/arkit-blendshapes';

export type RoomSignLocale = 'LIBRAS-BR' | 'LIBRAS-BA' | 'LIBRAS-SP' | 'ASL-US';

export type RoomConnectionStatus =
  'disconnected' | 'connecting' | 'connected' | 'reconnecting' | 'error';

export type WebRtcCallState =
  'idle' | 'negotiating' | 'connected' | 'degraded-subtitles-only' | 'error';

export type RoomFacialPreset = 'neutral' | 'question' | 'emphasis' | 'pain';

export interface IceServerConfig {
  urls: readonly string[];
  username?: string | null;
  credential?: string | null;
}

export interface IceConfigResponse {
  iceServers: readonly IceServerConfig[];
  turnConfigured: boolean;
}

export interface RoomParticipant {
  connectionId: string;
  displayName: string;
  locale: string;
}

export interface RoomJoined {
  roomId: string;
  selfConnectionId: string;
  participants: readonly RoomParticipant[];
}

export interface WebRtcSignal {
  roomId: string;
  fromConnectionId: string;
  targetConnectionId?: string | null;
  signalType: 'offer' | 'answer' | 'ice-candidate' | string;
  payloadJson: string;
}

export interface LiveBlendshapesRelay {
  roomId: string;
  senderId: string;
  timestampMs: number;
  faceBlendshapes: readonly number[];
}

export interface RoomTriageAlert {
  roomId: string;
  senderId: string;
  timestampMs: number;
  region: string;
  painScore: number;
  shouldAlert: boolean;
  requiresHumanConfirmation: boolean;
  disclaimer: string;
  suggestedPrompt?: string | null;
}

export interface TargetAvatarCommand {
  commandId: string;
  timestampMs: number;
  targetLanguage: string;
  conceptId: string;
  animationClipUrl?: string | null;
  fingerspellingFallback?: string | null;
  directionalVector?: string | null;
  crossFadeSeconds: number;
  faceBlendshapes: readonly number[];
  subtitleText: string;
  senderName?: string | null;
  originLabel?: string | null;
}

export interface RoomChatMessage {
  messageId: string;
  roomId: string;
  senderId: string;
  senderName: string;
  text: string;
  /** signed is what the camera read and spoken what the microphone heard, and not what somebody typed. */
  kind: 'chat' | 'quick-cue' | 'signed' | 'spoken' | string;
  originLabel: string;
  timestampMs: number;
}

/** What the avatar on the device of the other person did with a message. */
export type SigningState = 'signing' | 'signed' | 'text-only';

export interface SigningReport {
  messageId: string;
  state: SigningState;
}

export interface DirectConceptSignRequest {
  roomId: string;
  conceptId?: string | null;
  sourceGloss?: string | null;
  sourceLocale: RoomSignLocale;
  directionalVector?: string | null;
  isProperNoun?: boolean;
  properNounText?: string | null;
  timestampMs: number;
  faceBlendshapes: readonly number[];
}

function setChannel(weights: number[], name: string, value: number): void {
  const index = ARKIT_INDEX_BY_NAME.get(name);
  if (index !== undefined) {
    weights[index] = Math.min(1, Math.max(0, value));
  }
}

export function buildLiveFacialBlendshapes(preset: RoomFacialPreset): number[] {
  const weights = new Array<number>(ARKIT_52_BLENDSHAPES.length).fill(0);

  switch (preset) {
    case 'question':
      setChannel(weights, 'browInnerUp', 0.85);
      setChannel(weights, 'browOuterUpLeft', 0.78);
      setChannel(weights, 'browOuterUpRight', 0.78);
      setChannel(weights, 'eyeWideLeft', 0.35);
      setChannel(weights, 'eyeWideRight', 0.35);
      break;
    case 'emphasis':
      setChannel(weights, 'browInnerUp', 0.62);
      setChannel(weights, 'jawOpen', 0.3);
      setChannel(weights, 'mouthSmileLeft', 0.35);
      setChannel(weights, 'mouthSmileRight', 0.35);
      break;
    case 'pain':
      setChannel(weights, 'browDownLeft', 0.85);
      setChannel(weights, 'browDownRight', 0.85);
      setChannel(weights, 'eyeSquintLeft', 0.8);
      setChannel(weights, 'eyeSquintRight', 0.8);
      setChannel(weights, 'mouthStretchLeft', 0.7);
      setChannel(weights, 'mouthStretchRight', 0.7);
      break;
    case 'neutral':
    default:
      break;
  }

  return weights;
}

export function computeBlendshapePeak(blendshapes: readonly number[]): number {
  let peak = 0;
  for (const raw of blendshapes) {
    if (Number.isFinite(raw)) {
      const clamped = Math.min(1, Math.max(0, raw));
      if (clamped > peak) {
        peak = clamped;
      }
    }
  }
  return Number(peak.toFixed(3));
}
