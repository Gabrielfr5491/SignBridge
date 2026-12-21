import { StudioPersonalModel, studioClip } from './studio-personal-model';
import type { TrainingFrameInput } from './training.contracts';

function capture(side: number, variation: number, still = false): TrainingFrameInput[] {
  return Array.from({ length: 24 }, (_, i) => {
    const pose = Array<number>(99).fill(0);
    pose[33] = -0.2;
    pose[36] = 0.2;
    pose[70] = 0.6;
    pose[73] = 0.6;
    pose[46] = 0.1;
    pose[49] = 0.1;
    pose[39] = -0.2;
    pose[42] = 0.2;
    pose[45] = -0.2;
    pose[48] = 0.2 + side * (still ? 0.2 : 0.2 + i * 0.012) + variation;
    const hand = Array<number>(63).fill(0);
    for (let j = 0; j < 21; j++) hand[j * 3 + 1] = j * 0.005;
    return {
      timestampMs: i * 33,
      poseWorldLandmarks: pose,
      leftHandWorldLandmarks: [],
      rightHandWorldLandmarks: hand,
      faceBlendshapes: Array<number>(52).fill(0),
    };
  });
}

describe('StudioPersonalModel', () => {
  beforeEach(() => localStorage.clear());
  afterEach(() => localStorage.clear());
  it('uses real-frame features, requires independent captures and withheld checks before use', () => {
    const model = new StudioPersonalModel();
    for (const [label, side] of [
      ['Água', 1],
      ['Olá', -1],
    ] as const) {
      for (const variation of [0, 0.001, 0.002])
        expect(model.capture(label, capture(side, variation)).ok).toBe(true);
    }
    expect(model.ready()).toBe(false);
    expect(model.recognize(studioClip(capture(1, 0.004))!)).toBeNull();
    expect(model.beginValidation()).toBe(true);
    expect(model.capture('Água', capture(1, 0)).ok).toBe(false); // train replay
    expect(model.capture('Água', capture(-1, 0.004)).ok).toBe(false); // wrong class
    expect(model.capture('Água', capture(1, 0.004)).ok).toBe(true);
    expect(model.ready()).toBe(false);
    expect(model.capture('Olá', capture(-1, 0.004)).ok).toBe(true);
    expect(model.ready()).toBe(true);
    expect(model.labels().map((g) => g.examples)).toEqual([3, 3]);
    expect(model.recognize(studioClip(capture(1, 0.006))!)).toBe('Água');
    expect(model.recognize(studioClip(capture(-1, 0.006))!)).toBe('Olá');
    expect(localStorage.length).toBe(0);
    expect(model.saveLocally()).toBe(true);
    const restored = new StudioPersonalModel();
    expect(restored.ready()).toBe(true);
    expect(restored.recognize(studioClip(capture(-1, 0.008))!)).toBe('Olá');
    restored.clear();
    expect(localStorage.length).toBe(0);
    expect(restored.ready()).toBe(false);
  });
  it('rejects stationary captures and long tracking losses', () => {
    expect(studioClip(capture(1, 0, true))).toBeNull();
    const rows = capture(1, 0);
    for (let i = 8; i < 18; i++) rows[i].rightHandWorldLandmarks = [];
    expect(studioClip(rows)).toBeNull();
  });
});
