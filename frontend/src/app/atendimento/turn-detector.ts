import type { Landmarks } from './recognition';

export function atRest(frame: Landmarks): boolean {
  const p = frame.poseWorldLandmarks;
  if (p.length !== 99) return true;
  const waist = (p[70] + p[73]) / 2;
  return (
    (frame.leftHandWorldLandmarks.length !== 63 || p[46] >= waist - 0.04) &&
    (frame.rightHandWorldLandmarks.length !== 63 || p[49] >= waist - 0.04)
  );
}

// A neutral interval arms each turn. A lost stream never commits a partial phrase.
export class TurnDetector {
  private neutralSince: number | null = null;
  private last = -Infinity;
  private start = 0;
  private rows: number[][] = [];
  stage: 'rest' | 'ready' | 'signing' = 'rest';

  reset() {
    this.rows = [];
    this.neutralSince = null;
    this.last = -Infinity;
    this.stage = 'rest';
  }

  push(row: number[] | null, time: number): number[][] | 'retry' | null {
    if (!Number.isFinite(time) || time <= this.last) return null;
    if (time - this.last > 650) this.reset();
    this.last = time;
    if (!row) {
      this.neutralSince ??= time;
      if (this.stage === 'rest' && time - this.neutralSince >= 450) this.stage = 'ready';
      if (this.stage !== 'signing' || time - this.neutralSince < 850) return null;
      const clip = this.rows;
      const duration = this.neutralSince - this.start;
      this.reset();
      if (clip.length < 8 || duration < 500) return 'retry';
      return clip;
    }
    this.neutralSince = null;
    if (this.stage === 'rest') return null;
    if (this.stage === 'ready') {
      this.stage = 'signing';
      this.start = time;
    }
    if (time - this.start > 10000 || this.rows.length >= 360) {
      this.reset();
      return 'retry';
    }
    this.rows.push(row);
    return null;
  }
}
