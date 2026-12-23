import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { atRest } from '../atendimento/turn-detector';

/**
 * What a contributed recording contains, and nothing else. Layout 1, little endian, 456 bytes per frame:
 *   uint16  milliseconds since the first frame
 *   int16   25 pose points, 21 left hand points and 21 right hand points (x, y, z in tenths of a millimetre)
 *   uint8   52 facial expression coefficients (0 to 255)
 * A hand that was not seen is all zeros. tools/contributed_recordings.py reads the same layout.
 */
export const FRAME_BYTES = 456;
export const FACE_VALUES = 52;
const POSE_POINTS = 25;
const HAND_POINTS = 21;
const COORDINATES = (POSE_POINTS + 2 * HAND_POINTS) * 3;
const UNITS_PER_METER = 10000;

/** The recognition model reads 15 frames per second. */
export const FRAME_INTERVAL_MS = 60;
const MIN_FPS = 8;
const LEAD_MS = 500;
const REST_MS = 900;
const TAIL_MS = 500;
const START_TIMEOUT_MS = 5000;
/** A take ends here even with the hands up. Three sentences in a row need more time than one. */
export const MAX_MS = 10000;
export const MAX_CONVERSATION_MS = 20000;
const MIN_MS = 500;
const MIN_FRAMES = 8;
const MIN_HAND_SHARE = 0.5;
/** A sign cut out of a conversation keeps a little of what comes before and after it, and a quick one keeps more. */
const AROUND_MS = 200;
const MOST_AROUND_MS = 500;
const MIN_SIGN_FPS = 5;

export interface MotionFrame {
  /** Milliseconds since the first frame. */
  time: number;
  pose: number[];
  left: number[];
  right: number[];
  face: number[];
}

export function toFrame(payload: HolisticFramePayload, time: number): MotionFrame | null {
  if (payload.poseWorldLandmarks.length !== 99) return null;
  const hand = (points: number[]) => (points.length === HAND_POINTS * 3 ? points : []);
  return {
    time,
    pose: payload.poseWorldLandmarks.slice(0, POSE_POINTS * 3),
    left: hand(payload.leftHandWorldLandmarks),
    right: hand(payload.rightHandWorldLandmarks),
    face: payload.faceBlendshapes.length === FACE_VALUES ? payload.faceBlendshapes : [],
  };
}

export function pack(frames: readonly MotionFrame[]): string {
  const bytes = new Uint8Array(frames.length * FRAME_BYTES);
  const view = new DataView(bytes.buffer);
  frames.forEach((frame, index) => {
    const base = index * FRAME_BYTES;
    view.setUint16(base, Math.round(frame.time - frames[0].time), true);
    const write = (values: number[], offset: number) =>
      values.forEach((value, i) => {
        const units = Math.round(value * UNITS_PER_METER);
        view.setInt16(offset + i * 2, Math.max(-32767, Math.min(32767, units)), true);
      });
    write(frame.pose, base + 2);
    write(frame.left, base + 2 + POSE_POINTS * 6);
    write(frame.right, base + 2 + (POSE_POINTS + HAND_POINTS) * 6);
    frame.face.forEach((value, i) => {
      bytes[base + 2 + COORDINATES * 2 + i] = Math.round(Math.max(0, Math.min(1, value)) * 255);
    });
  });
  let binary = '';
  for (let i = 0; i < bytes.length; i += 8192)
    binary += String.fromCharCode(...bytes.subarray(i, i + 8192));
  return btoa(binary);
}

export function unpack(data: string): MotionFrame[] {
  const bytes = Uint8Array.from(atob(data), (char) => char.charCodeAt(0));
  const view = new DataView(bytes.buffer);
  const frames: MotionFrame[] = [];
  for (let base = 0; base + FRAME_BYTES <= bytes.length; base += FRAME_BYTES) {
    const read = (offset: number, points: number) =>
      Array.from(
        { length: points * 3 },
        (_, i) => view.getInt16(base + 2 + offset * 6 + i * 2, true) / UNITS_PER_METER,
      );
    const hand = (offset: number) => {
      const points = read(offset, HAND_POINTS);
      return points.some((value) => value !== 0) ? points : [];
    };
    const face = base + 2 + COORDINATES * 2;
    frames.push({
      time: view.getUint16(base, true),
      pose: read(0, POSE_POINTS),
      left: hand(POSE_POINTS),
      right: hand(POSE_POINTS + HAND_POINTS),
      face: Array.from(bytes.subarray(face, face + FACE_VALUES), (value) => value / 255),
    });
  }
  return frames;
}

export const hasHand = (frame: MotionFrame) => frame.left.length > 0 || frame.right.length > 0;

/** Wrists at the waist, or below the elbows with no hand in view. A blurred raised hand is not a rest. */
function resting(frame: MotionFrame): boolean {
  const pose = [...frame.pose, ...new Array<number>(99 - frame.pose.length).fill(0)];
  const { left, right } = frame;
  if (
    atRest({
      poseWorldLandmarks: pose,
      leftHandWorldLandmarks: left,
      rightHandWorldLandmarks: right,
    })
  )
    return true;
  const y = (point: number) => frame.pose[point * 3 + 1];
  return !hasHand(frame) && y(15) > y(13) && y(16) > y(14);
}

export type TakeProblem = 'still' | 'short' | 'hands' | 'slow' | 'body' | 'long';
export type TakeResult = { frames: MotionFrame[] } | { problem: TakeProblem };

/** Cuts one take out of the camera stream: it ends by itself when the person lowers the hands. */
export class TakeRecorder {
  private frames: MotionFrame[] = [];
  private begin: number | null = null;
  private active: number | null = null;
  private restSince: number | null = null;
  private seen = 0;
  private withBody = 0;

  constructor(private readonly longest = MAX_MS) {}

  /** Feeds one camera result. Returns the take when it is over. */
  push(payload: HolisticFramePayload, now: number): TakeResult | null {
    this.begin ??= now;
    this.seen++;
    const frame = toFrame(payload, now);
    if (frame) {
      this.withBody++;
      const last = this.frames.at(-1);
      if (!last || now - last.time >= FRAME_INTERVAL_MS) this.frames.push(frame);
      if (resting(frame)) this.restSince ??= now;
      else {
        this.restSince = null;
        if (hasHand(frame)) this.active ??= now;
      }
    }
    if (this.active === null) {
      if (now - this.begin < START_TIMEOUT_MS) return null;
      return { problem: this.withBody < this.seen / 2 ? 'body' : 'still' };
    }
    if (this.restSince !== null && now - this.restSince >= REST_MS) return this.finish();
    // Without a clear end there is no way to know that the sentence is complete.
    if (now - this.begin >= this.longest) return { problem: 'long' };
    return null;
  }

  /** Also used when the person ends the take with the button. */
  finish(): TakeResult {
    if (this.active === null) return { problem: 'still' };
    const start = this.active;
    const end = this.restSince ?? this.frames.at(-1)?.time ?? start;
    const signing = this.frames.filter((f) => f.time >= start && f.time <= end);
    if (end - start < MIN_MS) return { problem: 'short' };
    if (signing.length < MIN_FRAMES || (signing.length / (end - start)) * 1000 < MIN_FPS)
      return { problem: 'slow' };
    if (signing.filter(hasHand).length < signing.length * MIN_HAND_SHARE)
      return { problem: 'hands' };
    return {
      frames: this.frames.filter((f) => f.time >= start - LEAD_MS && f.time <= end + TAIL_MS),
    };
  }
}

/** One sign out of a conversation. Null when the camera stream does not have its beginning. */
export function cutSign(
  frames: readonly MotionFrame[],
  from: number,
  to: number,
): TakeResult | null {
  if (!frames.length || frames[0].time > from) return null;
  let cut: MotionFrame[] = [];
  for (let around = AROUND_MS; around <= MOST_AROUND_MS && cut.length < MIN_FRAMES; around += 100)
    cut = frames.filter((frame) => frame.time >= from - around && frame.time <= to + around);
  const seconds = cut.length ? (cut[cut.length - 1].time - cut[0].time) / 1000 : 0;
  if (cut.length < MIN_FRAMES || (cut.length - 1) / seconds < MIN_SIGN_FPS)
    return { problem: 'slow' };
  if (cut.filter(hasHand).length < cut.length * MIN_HAND_SHARE) return { problem: 'hands' };
  return { frames: cut };
}
