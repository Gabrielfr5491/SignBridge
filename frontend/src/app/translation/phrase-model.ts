import type { HolisticFramePayload } from '../contracts/holistic.contracts';

export type Clip = number[][];
export type Examples = Map<string, Clip[]>;

// Pose coordinates describe arm movement. Hand coordinates are local to each wrist.
export function features(frame: HolisticFramePayload): number[] | null {
  const pose = frame.poseWorldLandmarks;
  if (pose.length < 51) return null;
  const width = Math.hypot(...pose.slice(33, 36).map((v, i) => v - pose[36 + i]));
  if (!(width > 0.01)) return null;
  const vector = pose
    .slice(39, 51)
    .map((v, i) => (v - (pose[33 + (i % 3)] + pose[36 + (i % 3)]) / 2) / width);
  let visible = false;
  for (const hand of [frame.leftHandWorldLandmarks, frame.rightHandWorldLandmarks]) {
    const scale =
      hand.length >= 63 ? Math.hypot(...hand.slice(27, 30).map((v, i) => v - hand[i])) : 0;
    if (scale > 0.001) {
      visible = true;
      vector.push(1, ...hand.slice(3, 63).map((v, i) => (0.35 * (v - hand[i % 3])) / scale));
    } else vector.push(...Array(61).fill(0));
  }
  return visible && vector.every(Number.isFinite) ? vector : null;
}

// A sentence can contain finger articulation even when the arms barely move.
export function hasMeaningfulMovement(clip: Clip): boolean {
  if (clip.length < 8) return false;
  const first = clip[0];
  if (clip.some((row) => row.slice(0, 12).some((v, i) => Math.abs(v - first[i]) > 0.12)))
    return true;
  // Compare only observations where the same hand was detected; detector dropouts
  // cannot themselves be counted as movement.
  for (const start of [12, 73]) {
    const observed = clip.filter((row) => row[start] === 1 && row.length >= start + 61);
    if (observed.length < 4) continue;
    const reference = observed[0];
    const changed = observed.filter((row) =>
      row.slice(start + 1, start + 61).some((v, i) => Math.abs(v - reference[start + 1 + i]) > 0.1),
    );
    if (changed.length >= 2) return true;
  }
  return false;
}

// Bound comparison cost and keep temporal order across different signing speeds.
function sample(clip: Clip): Clip {
  return Array.from({ length: 32 }, (_, i) => clip[Math.round((i * (clip.length - 1)) / 31)]);
}

function distance(a: Clip, b: Clip): number {
  const x = sample(a),
    y = sample(b);
  let prev = Array<number>(33).fill(Infinity);
  prev[0] = 0;
  for (let i = 1; i <= 32; i++) {
    const row = Array<number>(33).fill(Infinity);
    for (let j = Math.max(1, i - 6); j <= Math.min(32, i + 6); j++) {
      let cost = 0;
      for (let k = 0; k < x[i - 1].length; k++) cost += (x[i - 1][k] - y[j - 1][k]) ** 2;
      row[j] = cost + Math.min(prev[j], row[j - 1], prev[j - 1]);
    }
    prev = row;
  }
  return Math.sqrt(prev[32] / 32);
}

// Closed vocabulary. Reject weak matches and close ties instead of guessing.
export function suggest(examples: Examples, clip: Clip): string | null {
  if (clip.length < 8 || examples.size < 2) return null;
  const ranked = [];
  for (const [label, clips] of examples) {
    if (clips.length < 3) return null;
    const scores = clips.map((c) => distance(c, clip)).sort((a, b) => a - b);
    ranked.push({ label, score: (scores[0] + scores[1]) / 2 });
  }
  ranked.sort((a, b) => a.score - b.score);
  const best = ranked[0];
  return best.score < 1.25 && best.score < 0.8 * ranked[1].score ? best.label : null;
}

// Keep the displayed Portuguese spelling, but ignore punctuation and case in duplicate checks.
export function parsePhrases(text: string): string[] | string {
  const labels = text
    .split(/\r?\n/)
    .map((line) => line.normalize('NFC').trim().replace(/\s+/g, ' '))
    .filter(Boolean);
  if (labels.length < 2 || labels.length > 6) return 'Escreva de 2 a 6 frases, uma por linha.';
  const keys = labels.map((label) =>
    label
      .toLocaleLowerCase('pt-BR')
      .replace(/[^\p{L}\p{N}]+/gu, ' ')
      .trim(),
  );
  if (keys.some((key) => !key) || labels.some((label) => label.length > 80))
    return 'Use letras ou números e até 80 caracteres por frase.';
  if (new Set(keys).size !== labels.length)
    return 'Há frases repetidas. Troque uma delas antes de continuar.';
  return labels;
}
