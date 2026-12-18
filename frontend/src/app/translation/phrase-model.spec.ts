import { Clip, Examples, parsePhrases, suggest } from './phrase-model';

const motion = (steps: number, reverse = false): Clip =>
  Array.from({ length: steps }, (_, i) => [4 * (reverse ? 1 - i / (steps - 1) : i / (steps - 1))]);
const a = motion(30),
  b = motion(30, true);
const samples: Examples = new Map([
  ['ida', [a, a, a]],
  ['volta', [b, b, b]],
]);

describe('Comparação temporal de frases', () => {
  it('preserva a direção em velocidades diferentes', () => {
    expect(suggest(samples, motion(18))).toBe('ida');
    expect(suggest(samples, motion(47, true))).toBe('volta');
  });
  it('recusa empates e movimentos distantes', () => {
    expect(
      suggest(
        new Map([
          ['a', [a, a, a]],
          ['b', [a, a, a]],
        ]),
        a,
      ),
    ).toBeNull();
    expect(
      suggest(
        samples,
        a.map(() => [20]),
      ),
    ).toBeNull();
  });
  it('exige exemplos completos e captura suficiente', () => {
    expect(suggest(samples, a.slice(0, 3))).toBeNull();
    expect(
      suggest(
        new Map([
          ['a', [a]],
          ['b', [b, b, b]],
        ]),
        a,
      ),
    ).toBeNull();
  });
});

describe('Vocabulário da sessão', () => {
  it('preserva acentos e descarta linhas vazias', () => {
    expect(parsePhrases('  Eu  preciso de ajuda.\r\n\nOnde é a sala? ')).toEqual([
      'Eu preciso de ajuda.',
      'Onde é a sala?',
    ]);
  });
  it('impede duplicatas e listas inválidas', () => {
    for (const input of [
      'Oi!\nOI',
      '?\nSim',
      'Sozinha',
      'a\nb\nc\nd\ne\nf\ng',
      'a'.repeat(81) + '\nb',
    ]) {
      expect(typeof parsePhrases(input)).toBe('string');
    }
  });
  it('distingue uma terceira trajetória de teste', () => {
    const set = new Map(samples);
    const third = a.map(([v]) => [v + 6]);
    set.set('longe', [third, third, third]);
    expect(
      suggest(
        set,
        motion(24).map(([v]) => [v + 6.1]),
      ),
    ).toBe('longe');
  });
});
