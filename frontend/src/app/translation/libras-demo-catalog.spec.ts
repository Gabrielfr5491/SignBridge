import { FEATURED_DEMO_PHRASE, resolveReviewedLibrasVideo } from './libras-demo-catalog';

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
});
