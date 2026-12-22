import { readFileSync } from 'node:fs';
import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { FRAME_BYTES, pack, TakeRecorder, TakeResult, toFrame, unpack } from './motion';

/** Wrist height in metres: negative is above the hips, as in MediaPipe. */
function payload(wrist: number, hands = true): HolisticFramePayload {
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

function run(
  parts: [milliseconds: number, frame: HolisticFramePayload][],
  step = 33,
): TakeResult | null {
  const recorder = new TakeRecorder();
  let now = 1000;
  for (const [duration, frame] of parts)
    for (let t = 0; t < duration; t += step, now += step) {
      const result = recorder.push(frame, now);
      if (result) return result;
    }
  return null;
}
const down = payload(0, false);
const up = payload(-0.4);

describe('recorded motion', () => {
  it('survives packing with a tenth of a millimetre of precision and keeps lost hands empty', () => {
    const first = toFrame(up, 500)!;
    const second = toFrame({ ...up, faceBlendshapes: [] }, 566)!;
    const data = pack([first, second]);
    expect(atob(data).length).toBe(2 * FRAME_BYTES);
    const [a, b] = unpack(data);
    expect([a.time, b.time]).toEqual([0, 66]);
    expect(a.left).toEqual([]);
    a.right.forEach((value, i) => expect(value).toBeCloseTo(first.right[i], 4));
    a.pose.forEach((value, i) => expect(value).toBeCloseTo(first.pose[i], 4));
    expect(a.face[0]).toBeCloseTo(0.5, 2);
  });

  it('writes the bytes that the training tools read', () => {
    const shared = readFileSync('../tools/tests/contributed_take.txt', 'utf8').trim();
    const series = (length: number, value: (i: number) => number) =>
      Array.from({ length }, (_, i) => value(i));
    const frame = (time: number) => ({
      time,
      pose: series(75, (i) => (i - 37) / 100),
      left: [],
      right: series(63, (i) => (i + 1) / 1000),
      face: series(52, (i) => (i * 5) / 255),
    });
    expect(pack([frame(900), frame(966)])).toBe(shared);
  });

  it('ignores a frame without a body', () => {
    expect(toFrame({ ...up, poseWorldLandmarks: [] }, 0)).toBeNull();
  });
});

describe('one take', () => {
  it('ends when the hands go down and drops the waiting time around the sentence', () => {
    const result = run([
      [2000, down],
      [2000, up],
      [2000, down],
    ]);
    expect(result).toHaveProperty('frames');
    const { frames } = result as { frames: { time: number }[] };
    const duration = frames.at(-1)!.time - frames[0].time;
    expect(duration).toBeGreaterThan(2500);
    expect(duration).toBeLessThan(3200);
    // 15 frames per second, as in the training data.
    expect(frames.length).toBeLessThan(50);
  });

  it('does not end when a raised hand is lost for a while', () => {
    expect(
      run([
        [1000, up],
        [1500, payload(-0.4, false)],
        [500, up],
      ]),
    ).toBeNull();
  });

  it.each([
    ['nobody signed', 'still', [[6000, down]], 33],
    ['no body in view', 'body', [[6000, { ...down, poseWorldLandmarks: [] }]], 33],
    [
      'a single quick movement',
      'short',
      [
        [200, up],
        [1500, down],
      ],
      33,
    ],
    ['the hands never went down', 'long', [[11000, up]], 33],
    [
      'the device is too slow',
      'slow',
      [
        [3000, up],
        [2000, down],
      ],
      200,
    ],
    [
      'hands out of view',
      'hands',
      [
        [300, up],
        [2500, payload(-0.4, false)],
        [1500, down],
      ],
      33,
    ],
  ] as [string, string, [number, HolisticFramePayload][], number][])(
    'explains when %s',
    (_, problem, parts, step) => expect(run(parts, step)).toEqual({ problem }),
  );
});
