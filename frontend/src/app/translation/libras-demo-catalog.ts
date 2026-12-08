import { PhraseCatalogEntry } from './text-to-sign.contracts';

export interface SituationPhraseGroup {
  id: 'greeting' | 'info' | 'campus';
  label: string;
  phrases: readonly string[];
}

export const FEATURED_DEMO_PHRASE = 'Olá, onde fica o banheiro?';

export const SITUATION_PHRASE_GROUPS: readonly SituationPhraseGroup[] = [
  {
    id: 'campus',
    label: 'Campus',
    phrases: [
      'Olá, onde fica o banheiro?',
      'Sou aluno e preciso de ajuda na aula',
      'A reunião é às 14h',
      'Minha irmã ajuda meu irmão',
    ],
  },
  {
    id: 'info',
    label: 'Pedir informação',
    phrases: ['Quero água, por favor', 'Não quero água', 'Eu te ajudo', 'Vou ao banco'],
  },
  {
    id: 'greeting',
    label: 'Apresentação',
    phrases: ['Olá, tudo bem?', 'Bom dia, eu sou estudante', 'Muito obrigado pela ajuda'],
  },
];

export const LOCAL_REVIEWED_LIBRAS_VIDEOS: Readonly<
  Record<string, { videoUrl: string; vttUrl: string }>
> = {
  'ola onde fica o banheiro': {
    videoUrl: 'assets/videos/libras/ola-onde-fica-o-banheiro.webm',
    vttUrl: 'assets/videos/libras/ola-onde-fica-o-banheiro.vtt',
  },
  'sou aluno e preciso de ajuda na aula': {
    videoUrl: 'assets/videos/libras/preciso-de-ajuda-na-aula.webm',
    vttUrl: 'assets/videos/libras/preciso-de-ajuda-na-aula.vtt',
  },
  'quero agua por favor': {
    videoUrl: 'assets/videos/libras/quero-agua-por-favor.webm',
    vttUrl: 'assets/videos/libras/quero-agua-por-favor.vtt',
  },
  'quero agua': {
    videoUrl: 'assets/videos/libras/quero-agua-por-favor.webm',
    vttUrl: 'assets/videos/libras/quero-agua-por-favor.vtt',
  },
  'nao quero agua': {
    videoUrl: 'assets/videos/libras/nao-quero-agua.webm',
    vttUrl: 'assets/videos/libras/nao-quero-agua.vtt',
  },
  'eu te ajudo': {
    videoUrl: 'assets/videos/libras/eu-te-ajudo.webm',
    vttUrl: 'assets/videos/libras/eu-te-ajudo.vtt',
  },
  'voce me ajuda': {
    videoUrl: 'assets/videos/libras/eu-te-ajudo.webm',
    vttUrl: 'assets/videos/libras/eu-te-ajudo.vtt',
  },
  'ola tudo bem': {
    videoUrl: 'assets/videos/libras/sinal-ola.webm',
    vttUrl: 'assets/videos/libras/sinal-ola.vtt',
  },
  'bom dia eu sou estudante': {
    videoUrl: 'assets/videos/libras/sinal-ola.webm',
    vttUrl: 'assets/videos/libras/sinal-ola.vtt',
  },
  'muito obrigado pela ajuda': {
    videoUrl: 'assets/videos/libras/sinal-obrigado.webm',
    vttUrl: 'assets/videos/libras/sinal-obrigado.vtt',
  },
  'estou melhor obrigado': {
    videoUrl: 'assets/videos/libras/sinal-obrigado.webm',
    vttUrl: 'assets/videos/libras/sinal-obrigado.vtt',
  },
};

export function normalizeComparablePhrase(text: string): string {
  return text
    .trim()
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toLowerCase()
    .replace(/[^a-z0-9\s]/g, ' ')
    .replace(/\s+/g, ' ')
    .trim();
}

export function resolveReviewedLibrasVideo(
  phraseText: string,
  targetLocale: string,
  serverVideoUrl?: string | null,
  serverVttUrl?: string | null,
): { videoUrl: string; vttUrl: string | null } | null {
  if (!targetLocale.startsWith('LIBRAS')) {
    return null;
  }

  if (serverVideoUrl) {
    return { videoUrl: serverVideoUrl, vttUrl: serverVttUrl ?? null };
  }

  const key = normalizeComparablePhrase(phraseText);
  const local = LOCAL_REVIEWED_LIBRAS_VIDEOS[key];
  return local ? { videoUrl: local.videoUrl, vttUrl: local.vttUrl } : null;
}

export type { PhraseCatalogEntry };
