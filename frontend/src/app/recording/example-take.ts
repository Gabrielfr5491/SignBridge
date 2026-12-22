import { ARKIT_52_BLENDSHAPES } from '../contracts/arkit-blendshapes';
import { MotionFrame } from './motion';

/** An open hand, wrist first, with the fingers up. Metres, y grows downwards as in MediaPipe. */
function openHand(side: 1 | -1): number[] {
  const points = [0, 0, 0];
  [-0.055, -0.026, 0, 0.024, 0.046].forEach((spread, finger) => {
    const length = finger === 0 ? 0.1 : [0, 0.165, 0.18, 0.168, 0.14][finger];
    for (const part of [0.45, 0.68, 0.86, 1])
      points.push(-side * spread * (0.6 + part * 0.6), -length * part, 0);
  });
  return points;
}

/** An invented movement that only shows what the drawing looks like. It is not a sign. */
export function exampleTake(): MotionFrame[] {
  const face = ARKIT_52_BLENDSHAPES.map((name) => (name === 'mouthSmileLeft' ? 0.8 : 0));
  return Array.from({ length: 45 }, (_, i) => {
    const turn = (i / 45) * Math.PI * 2;
    const reach = Math.sin(turn) * 0.05;
    const lift = Math.cos(turn) * 0.04;
    const pose = new Array<number>(75).fill(0);
    const set = (index: number, x: number, y: number) => pose.splice(index * 3, 2, x, y);
    set(2, 0.035, -0.71);
    set(5, -0.035, -0.71);
    set(7, 0.08, -0.7);
    set(8, -0.08, -0.7);
    set(9, 0.025, -0.65);
    set(10, -0.025, -0.65);
    set(11, 0.18, -0.48);
    set(12, -0.18, -0.48);
    set(13, 0.29, -0.22);
    set(14, -0.29, -0.22);
    set(15, 0.25 + reach, -0.4 + lift);
    set(16, -0.25 + reach, -0.4 - lift);
    set(23, 0.11, 0);
    set(24, -0.11, 0);
    return { time: i * 66, pose, left: openHand(1), right: openHand(-1), face };
  });
}
