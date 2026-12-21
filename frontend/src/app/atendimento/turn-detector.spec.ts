import { atRest, TurnDetector } from './turn-detector';

describe('Pausas entre turnos', () => {
  it('ignora movimento inicial e quedas breves e produz apenas um turno por pausa', () => {
    const detector = new TurnDetector();
    for (let t = 0; t < 500; t += 100) expect(detector.push([t], t)).toBeNull();
    for (let t = 500; t <= 1100; t += 100) detector.push(null, t);
    for (let t = 1200; t <= 2400; t += 100) detector.push(t === 1800 ? null : [t], t);
    for (let t = 2500; t <= 3300; t += 100) expect(detector.push(null, t)).toBeNull();
    expect(detector.push(null, 3400)).toHaveLength(12);
    expect(detector.push(null, 3500)).toBeNull();
  });
  it('descarta uma captura interrompida ou muito longa', () => {
    const d = new TurnDetector();
    d.push(null, 0);
    d.push(null, 500);
    for (let t = 600; t <= 1600; t += 100) d.push([t], t);
    expect(d.push(null, 3000)).toBe('retry');
    expect(d.stage).toBe('rest');
    d.push(null, 3500);
    for (let t = 3600; t <= 13600; t += 100) d.push([t], t);
    expect(d.push([0], 13700)).toBe('retry');
    d.reset();
    expect(d.stage).toBe('rest');
  });
});

it('does not interpret lost tracking of a raised hand as the end of a phrase', () => {
  const pose = Array(99).fill(0);
  pose[70] = pose[73] = 0.5;
  pose[46] = -0.2;
  pose[49] = 0.7;
  expect(
    atRest({ poseWorldLandmarks: pose, leftHandWorldLandmarks: [], rightHandWorldLandmarks: [] }),
  ).toBe(false);
  pose[46] = 0.7;
  expect(
    atRest({ poseWorldLandmarks: pose, leftHandWorldLandmarks: [], rightHandWorldLandmarks: [] }),
  ).toBe(true);
});
it('does not join phrases across long camera gaps but preserves brief occlusion', () => {
  const d = new TurnDetector();
  d.push(null, 0);
  d.push(null, 500);
  for (let t = 600; t <= 1000; t += 100) d.push([t], t);
  expect(d.gap(1100)).toBe(false);
  expect(d.gap(1200)).toBe(false);
  for (let t = 1300; t <= 1800; t += 100) d.push([t], t);
  for (let t = 1900; t <= 2700; t += 100) expect(d.push(null, t)).toBeNull();
  expect(d.push(null, 2800)).toHaveLength(11);
  d.push(null, 2900);
  d.push(null, 3400);
  for (let t = 3500; t <= 4400; t += 100) d.push([t], t);
  expect(d.gap(4500)).toBe(false);
  expect(d.gap(4800)).toBe(true);
  expect(d.stage).toBe('rest');
  for (let t = 4900; t <= 5900; t += 100) expect(d.push(null, t)).toBeNull();
});
