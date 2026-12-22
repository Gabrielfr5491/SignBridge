import { readFileSync } from 'node:fs';
import { TUTOR_REVIEWED_LESSONS } from '../training/tutor-lessons.catalog';
import {
  FEATURED_DEMO_PHRASE,
  LOCAL_LIBRAS_DEMO_ENTRIES,
  resolveReviewedLibrasVideo,
} from './libras-demo-catalog';

describe('local Libras video coverage', () => {
  it.each([
    ['Eu te ajudo', 'eu-te-ajudo.webm'],
    ['Quero água, por favor!', 'quero-agua-por-favor.webm'],
    [FEATURED_DEMO_PHRASE, 'ola-onde-fica-o-banheiro.webm'],
  ])('matches the complete phrase %s to the intended clip', (phrase, file) => {
    expect(resolveReviewedLibrasVideo(phrase, 'LIBRAS-BR')?.videoUrl).toContain(file);
  });

  it.each([
    'Você me ajuda?',
    'Eu te ajudo?',
    'Quero água',
    'Olá, tudo bem?',
    'Bom dia, eu sou estudante',
    'Muito obrigado pela ajuda',
    'Estou melhor, obrigado',
  ])('does not substitute an unrelated or partial clip for %s', (phrase) => {
    expect(resolveReviewedLibrasVideo(phrase, 'LIBRAS-BR')).toBeNull();
  });

  it('lets the browser notice when a clip is recorded again under the same name', () => {
    const { headers } = JSON.parse(readFileSync('vercel.json', 'utf8')) as {
      headers: { source: string; headers: { value: string }[] }[];
    };
    const keptForever = headers
      .filter((rule) => rule.headers.some(({ value }) => value.includes('immutable')))
      .map((rule) => new RegExp(`^${rule.source}$`));
    const clips = [...Object.values(LOCAL_LIBRAS_DEMO_ENTRIES), ...TUTOR_REVIEWED_LESSONS];

    expect(keptForever.some((rule) => rule.test('/assets/avatars/brunette-t.glb'))).toBe(true);
    for (const url of clips.flatMap((clip) => [clip.videoUrl, clip.posterUrl, clip.vttUrl])) {
      expect(keptForever.some((rule) => rule.test(`/${url}`))).toBe(false);
    }
  });
});
