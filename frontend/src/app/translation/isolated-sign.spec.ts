import { guessSign, signScores, vocabulary } from './isolated-sign';

describe('Modelo de sinais isolados', () => {
  it('recusa sequências incompletas e mãos ausentes', () => {
    expect(guessSign([])).toBeNull();
    expect(guessSign(Array(24).fill(null))).toBeNull();
  });
  it('gera um escore finito para cada sinal', () => {
    const clip = Array.from({ length: 24 }, (_, i) =>
      Array.from({ length: 44 }, (_, j) => Math.sin(i + j)),
    );
    const scores = signScores(clip);
    expect(new Set(vocabulary).size).toBe(20);
    expect(scores?.length).toBe(20);
    expect(scores?.every(Number.isFinite)).toBe(true);
  });
});
