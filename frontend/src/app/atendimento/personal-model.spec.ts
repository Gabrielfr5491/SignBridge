import { PersonalModel } from './personal-model';
import { topics } from './live-topics';
import { phraseBank } from './phrase-bank';

const movement = (x: number, n = 16) =>
  Array.from({ length: n }, (_, i) => [x, Math.sin((i / (n - 1)) * Math.PI)]);
describe('Treino pessoal de frases', () => {
  it('oferece 100 frases diferentes por contexto', () => {
    const banks = topics.map(phraseBank);
    expect(banks.map((b) => b.length)).toEqual([30, 25, 15, 15, 15]);
    expect(new Set(banks.flat()).size).toBe(100);
  });
  it('recusa repouso, valida cada frase separadamente e rejeita dúvida', () => {
    const model = new PersonalModel(['A', 'B']);
    expect(model.read([[0]]).error).toBeTruthy();
    expect(model.read(Array(16).fill([0])).error).toBeTruthy();
    expect(model.step).toBe(0);
    for (const x of [0, 0, 0, 2, 2, 2]) model.read(movement(x));
    expect(model.checking).toBe(true);
    expect(model.read(movement(2)).error).toBeTruthy();
    expect(model.step).toBe(6);
    model.read(movement(0, 20));
    model.read(movement(2, 21));
    expect(model.ready).toBe(true);
    expect(model.read(movement(1)).phrase).toBeUndefined();
    expect(model.read(movement(5)).phrase).toBeUndefined();
    expect(model.read(movement(2, 24)).phrase).toBe('B');
    expect(model.read(movement(0, 12)).phrase).toBe('A');
  });
});

it('restaura as trajetórias sem vídeos e rejeita uma cópia incompleta', () => {
  const model = new PersonalModel(['Primeira', 'Segunda']);
  const sample = (x: number) => movement(x).map((row) => [...row, ...Array(184).fill(0)]);
  for (const x of [0, 0, 0, 2, 2, 2, 0, 2]) model.read(sample(x));
  const copy = JSON.parse(JSON.stringify(model.snapshot()));
  expect(PersonalModel.restore(copy).read(sample(2)).phrase).toBe('Segunda');
  copy.clips[0].pop();
  expect(() => PersonalModel.restore(copy)).toThrow();
});

it('accepts finger movement with stationary wrists but not hand detector dropouts', () => {
  const model = new PersonalModel(['A', 'B']);
  const sample = (moving: boolean) =>
    Array.from({ length: 16 }, (_, i) => {
      const row = Array(186).fill(0);
      row[12] = 1;
      if (moving) row[20] = (0.2 * i) / 15;
      return row;
    });
  const lost = sample(false).map((row, i) => {
    if (i > 7) row[12] = 0;
    return row;
  });
  expect(model.read(lost).error).toBeTruthy();
  expect(model.step).toBe(0);
  expect(model.read(sample(true)).error).toBeUndefined();
  expect(model.step).toBe(1);
});
