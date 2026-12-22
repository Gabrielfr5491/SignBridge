import { existsSync, readFileSync } from 'node:fs';
import { TUTOR_REVIEWED_LESSONS } from '../training/tutor-lessons.catalog';
import {
  FEATURED_DEMO_PHRASE,
  LOCAL_LIBRAS_DEMO_ENTRIES,
  resolveReviewedLibrasVideo,
  SERVICE_DEMO_PHRASES,
} from './libras-demo-catalog';

describe('local Libras video coverage', () => {
  it.each([
    ['Eu te ajudo', 'eu-te-ajudo.webm'],
    ['Quero água, por favor!', 'quero-agua-por-favor.webm'],
    [FEATURED_DEMO_PHRASE, 'ola-onde-fica-o-banheiro.webm'],
    ['Bom dia! Posso ajudar?', 'bom-dia-posso-ajudar.webm'],
  ])('matches the complete phrase %s to the intended clip', (phrase, file) => {
    expect(resolveReviewedLibrasVideo(phrase, 'LIBRAS-BR')?.videoUrl).toContain(file);
  });

  it.each([
    'Você me ajuda?',
    'Eu te ajudo?',
    'Seu documento está pronto?',
    'Quero água',
    'Olá, tudo bem?',
    'Bom dia, eu sou estudante',
    'Muito obrigado pela ajuda',
    'Estou melhor, obrigado',
  ])('does not substitute an unrelated or partial clip for %s', (phrase) => {
    expect(resolveReviewedLibrasVideo(phrase, 'LIBRAS-BR')).toBeNull();
  });

  it.each(SERVICE_DEMO_PHRASES)('ships the video, captions and poster of "%s"', (phrase) => {
    const clip = resolveReviewedLibrasVideo(phrase, 'LIBRAS-BR');
    for (const url of [clip?.videoUrl, clip?.vttUrl, clip?.posterUrl]) {
      expect(url && existsSync(`public/${url}`)).toBe(true);
    }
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
