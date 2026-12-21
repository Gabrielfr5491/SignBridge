import type { Landmarks } from './recognition';

export function atRest(frame: Landmarks): boolean {
  const p = frame.poseWorldLandmarks;
  if (p.length !== 99 || ![p[46], p[49], p[70], p[73]].every(Number.isFinite)) return false;
  const waist = (p[70] + p[73]) / 2;
  return p[46] >= waist - 0.04 && p[49] >= waist - 0.04;
}

// A neutral interval arms each turn. A lost stream never commits a partial phrase.
export class TurnDetector {
  private neutralSince: number | null = null;
  private last = -Infinity;
  private start = 0;
  private gapSince: number | null = null;
  private rows: number[][] = [];
  stage: 'rest' | 'ready' | 'signing' = 'rest';

  reset() {
    this.rows = [];
    this.neutralSince = null;
    this.gapSince = null;
    this.last = -Infinity;
    this.stage = 'rest';
  }

  // Missing hands while the wrists are raised are not a resting pose.
  // A brief tracking loss neither ends the utterance nor fabricates landmarks.
  gap(time: number): boolean {
    if (!Number.isFinite(time) || time <= this.last) return false;
    this.neutralSince = null;
    this.gapSince ??= time;
    if (this.stage !== 'signing' || time - this.gapSince > 250 || time - this.last > 650) {
      const interrupted = this.stage === 'signing';
      this.reset();
      this.last = time;
      return interrupted;
    }
    this.last = time;
    return false;
  }

  push(row: number[] | null, time: number): number[][] | 'retry' | null {
    if (!Number.isFinite(time) || time <= this.last) return null;
    if (time - this.last > 650 || (this.gapSince !== null && time - this.gapSince > 250)) {
      const interrupted = this.stage === 'signing';
      this.reset();
      if (interrupted) {
        this.last = time;
        if (!row) this.neutralSince = time;
        return 'retry';
      }
    }
    this.gapSince = null;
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
