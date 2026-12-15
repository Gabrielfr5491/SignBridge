// This module also runs in the offline trainer. No transport, frame logging or persistence.
export interface Landmarks {
  poseWorldLandmarks: number[];
  leftHandWorldLandmarks: number[];
  rightHandWorldLandmarks: number[];
}
export interface Model {
  version: string;
  labels: string[];
  centers: number[][];
  threshold: number;
  margin: number;
}
export const version = 'recepcao-1';
const steps = 8;
const width = 18;

export function feature(frame: Landmarks): number[] | null {
  const pose = frame.poseWorldLandmarks;
  if (pose.length !== 99) return null;
  const values: number[] = [];
  for (const [i, hand] of [frame.leftHandWorldLandmarks, frame.rightHandWorldLandmarks].entries()) {
    if (hand.length !== 63) {
      values.push(...Array(9).fill(0));
      continue;
    }
    const wrist = (15 + i) * 3;
    values.push(1, pose[wrist], pose[wrist + 1], pose[wrist + 2]);
    for (const tip of [4, 8, 12, 16, 20]) {
      values.push(
        5 *
          Math.hypot(
            hand[tip * 3] - hand[0],
            hand[tip * 3 + 1] - hand[1],
            hand[tip * 3 + 2] - hand[2],
          ),
      );
    }
  }
  return (values[0] || values[9]) && values.every(Number.isFinite) ? values : null;
}

export function vector(frames: (number[] | null)[]): number[] | null {
  const good = frames.filter((v): v is number[] => !!v);
  if (good.length < steps || !frames.at(-1) || good.length < frames.length * 0.8) return null;
  const sampled = Array.from(
    { length: steps },
    (_, i) => good[Math.round((i * (good.length - 1)) / (steps - 1))],
  );
  const moving = sampled.some((row) =>
    row.some((v, j) => j % 9 !== 0 && Math.abs(sampled[0][j] - v) > 0.045),
  );
  return moving ? sampled.flat() : null;
}
export function validModel(m: Model | null, allowed: string[]): m is Model {
  return (
    !!m &&
    m.version === version &&
    Number.isFinite(m.threshold) &&
    m.threshold > 0 &&
    Number.isFinite(m.margin) &&
    m.margin > 0 &&
    Array.isArray(m.labels) &&
    m.labels.length > 0 &&
    new Set(m.labels).size === m.labels.length &&
    m.labels.every((id) => allowed.includes(id)) &&
    Array.isArray(m.centers) &&
    m.centers.length === m.labels.length &&
    m.centers.every(
      (row) => Array.isArray(row) && row.length === steps * width && row.every(Number.isFinite),
    )
  );
}
export function rank(input: number[], model: Model) {
  return model.centers
    .map((row, i) => ({
      label: model.labels[i],
      distance: Math.sqrt(row.reduce((sum, v, j) => sum + (v - input[j]) ** 2, 0) / row.length),
    }))
    .sort((a, b) => a.distance - b.distance);
}
export function suggest(input: number[] | null, model: Model): string | null {
  if (!input || input.length !== steps * width) return null;
  const [best, second] = rank(input, model);
  return best &&
    best.distance <= model.threshold &&
    (!second || second.distance - best.distance >= model.margin)
    ? best.label
    : null;
}
