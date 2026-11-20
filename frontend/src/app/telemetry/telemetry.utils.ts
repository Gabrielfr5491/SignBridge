export function computePercentile(samples: readonly number[], percentile: number): number {
  if (samples.length === 0) {
    return 0;
  }

  const sorted = [...samples].sort((a, b) => a - b);
  const clampedP = Math.min(1, Math.max(0, percentile));
  const index = Math.min(sorted.length - 1, Math.floor(sorted.length * clampedP));
  return Number((sorted[index] ?? 0).toFixed(2));
}

export function computeAverageFps(frameIntervalsMs: readonly number[]): number {
  if (frameIntervalsMs.length === 0) {
    return 0;
  }

  const sum = frameIntervalsMs.reduce((acc, val) => acc + val, 0);
  const avgMs = sum / frameIntervalsMs.length;
  if (avgMs <= 0) {
    return 0;
  }

  return Number((1000 / avgMs).toFixed(1));
}
