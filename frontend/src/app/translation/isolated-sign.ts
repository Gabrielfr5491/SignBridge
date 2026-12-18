import type { HolisticFramePayload } from '../contracts/holistic.contracts';
import { signModel } from './sign-weights';

const spelling: Record<string, string> = { Maca: 'Maçã', America: 'América' };
export const vocabulary = signModel.labels.map((label) => spelling[label] ?? label);

// Same order and units as tools/real_libras/train.py. Only hold compact vectors.
export function signFrame(frame: HolisticFramePayload): number[] | null {
  const p = frame.poseWorldLandmarks;
  if (p.length < 51) return null;
  const width = Math.hypot(p[33] - p[36], p[34] - p[37], p[35] - p[38]);
  if (width < 0.05) return null;
  const row = p.slice(39, 51).map((v, i) => (v - (p[33 + (i % 3)] + p[36 + (i % 3)]) / 2) / width);
  for (const h of [frame.leftHandWorldLandmarks, frame.rightHandWorldLandmarks]) {
    const scale = h.length >= 63 ? Math.hypot(h[27] - h[0], h[28] - h[1], h[29] - h[2]) : 0;
    if (scale < 0.01) {
      row.push(...Array(16).fill(0));
      continue;
    }
    row.push(1);
    for (const finger of [4, 8, 12, 16, 20]) {
      for (let axis = 0; axis < 3; axis++) row.push((h[3 * finger + axis] - h[axis]) / scale);
    }
  }
  if ((!row[12] && !row[28]) || !row.every(Number.isFinite)) return null;
  return row.map((v) => Math.max(-4, Math.min(4, v)));
}

export function signScores(frames: (number[] | null)[]): number[] | null {
  if (frames.length < 12) return null;
  const visible = Array.from(
    { length: 24 },
    (_, i) => frames[Math.round((i * (frames.length - 1)) / 23)],
  ).filter((row): row is number[] => row !== null);
  if (visible.length < 3) return null;
  const rows = Array.from(
    { length: 16 },
    (_, i) => visible[Math.round((i * (visible.length - 1)) / 15)],
  );
  const means = [],
    deviations = [],
    minima = [],
    maxima = [],
    motion = [];
  for (let j = 0; j < 44; j++) {
    const values = rows.map((row) => row[j]);
    const mean = values.reduce((a, b) => a + b, 0) / 16;
    means.push(mean);
    deviations.push(Math.sqrt(values.reduce((a, b) => a + (b - mean) ** 2, 0) / 16));
    minima.push(Math.min(...values));
    maxima.push(Math.max(...values));
    motion.push(values.slice(1).reduce((a, b, i) => a + Math.abs(b - values[i]), 0) / 15);
  }
  const x = [...means, ...deviations, ...minima, ...maxima, ...motion];
  return signModel.weights.map((weights, i) =>
    weights.reduce((s, w, k) => s + w * x[k], signModel.bias[i]),
  );
}

export function guessSign(frames: (number[] | null)[]): string | null {
  const scores = signScores(frames);
  if (!scores || !scores.every(Number.isFinite)) return null;
  const sorted = [...scores].sort((a, b) => b - a);
  if (sorted[0] - sorted[1] < 0.25) return null;
  return vocabulary[scores.indexOf(sorted[0])];
}
