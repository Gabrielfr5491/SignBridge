import { TurnDetector } from './turn-detector';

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
    expect(d.push(null, 3000)).toBeNull();
    expect(d.stage).toBe('rest');
    d.push(null, 3500);
    for (let t = 3600; t <= 13600; t += 100) d.push([t], t);
    expect(d.push([0], 13700)).toBe('retry');
    d.reset();
    expect(d.stage).toBe('rest');
  });
});
