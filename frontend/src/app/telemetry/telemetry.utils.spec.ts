import { computeAverageFps, computePercentile } from './telemetry.utils';

describe('telemetry.utils', () => {
  it('computes percentiles safely for empty and populated samples', () => {
    expect(computePercentile([], 0.95)).toBe(0);
    expect(computePercentile([40, 10, 30, 20, 50], 0.5)).toBe(30);
    expect(computePercentile([40, 10, 30, 20, 50], 0.95)).toBe(50);
  });

  it('computes average FPS from frame intervals', () => {
    expect(computeAverageFps([])).toBe(0);
    expect(computeAverageFps([33.33, 33.33, 33.33])).toBe(30);
    expect(computeAverageFps([16.6667, 16.6667])).toBe(60);
  });
});
