import { PhraseCatalogEntry, TextToSignPlaybackItem } from './text-to-sign.contracts';

export type SituationId = 'welcome' | 'request' | 'finish' | 'campus' | 'info' | 'greeting';

export interface SituationPhraseGroup {
  id: SituationId;
  label: string;
  phrases: readonly string[];
}

export interface LocalLibrasDemoEntry {
  id: string;
  phrase: string;
  videoUrl: string;
  vttUrl: string;
  posterUrl: string;
  glossSummary: string;
  featuredTutorConceptId: string;
  items: readonly TextToSignPlaybackItem[];
}

export const FEATURED_DEMO_PHRASE = 'Olá, onde fica o banheiro?';

export const AVAILABLE_VIDEO_DEMO_PHRASES: readonly string[] = [
  'Olá, onde fica o banheiro?',
  'Quero água, por favor',
  'Eu te ajudo',
];

/** Frases de quem atende que têm vídeo gravado, na ordem de um atendimento. */
export const SERVICE_DEMO_PHRASES: readonly string[] = [
  'Bom dia! Posso ajudar?',
  'Preciso do seu documento, por favor',
  'Espere um momento, por favor',
  'Seu documento está pronto',
];

/** Frases de quem atende. O avatar tem sinais para cada uma delas, do começo ao fim. */
export const SERVICE_PHRASE_GROUPS: readonly SituationPhraseGroup[] = [
  {
    id: 'welcome',
    label: 'Receber',
    phrases: [
      'Bom dia! Posso ajudar?',
      'Qual é o seu nome?',
      'Espere um momento, por favor',
      'Vou chamar o intérprete',
    ],
  },
  {
    id: 'request',
    label: 'Pedir informações',
    phrases: [
      'Preciso do seu documento, por favor',
      'Escreva aqui, por favor',
      'Assine aqui, por favor',
      'Não entendi, repita por favor',
    ],
  },
  {
    id: 'finish',
    label: 'Concluir',
    phrases: [
      'Seu documento está pronto',
      'O pagamento é aqui',
      'Volte amanhã',
      'Obrigado, volte sempre',
    ],
  },
];

export const SITUATION_PHRASE_GROUPS: readonly SituationPhraseGroup[] = [
  ...SERVICE_PHRASE_GROUPS,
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
    label: 'Dia a dia',
    phrases: ['Quero água, por favor', 'Não quero água', 'Eu te ajudo', 'Vou ao banco'],
  },
  {
    id: 'greeting',
    label: 'Apresentação',
    phrases: ['Olá, tudo bem?', 'Bom dia, eu sou estudante', 'Muito obrigado pela ajuda'],
  },
];

function makeDemoItem(
  conceptId: string,
  gloss: string,
  slug: string,
  options: {
    directionalVector?: string;
    facialExpressionHint?: string;
    validationStatus?: 'VALIDADO' | 'PENDENTE_VALIDACAO';
    clipUrl?: string;
  } = {},
): TextToSignPlaybackItem {
  return {
    conceptId,
    gloss,
    isFingerspelling: false,
    fingerspellingWord: null,
    directionalVector: options.directionalVector ?? 'NONE',
    facialExpressionHint: options.facialExpressionHint ?? 'NEUTRAL',
    validationStatus: options.validationStatus ?? 'PENDENTE_VALIDACAO',
    usedRegionalFallback: false,
    clipUrl: options.clipUrl ?? `/api/clips/concepts/${slug}.glb?locale=LIBRAS-BR`,
    letterClipUrls: [],
  };
}

export const LOCAL_LIBRAS_DEMO_ENTRIES: Readonly<Record<string, LocalLibrasDemoEntry>> = {
  'bom dia posso ajudar': {
    id: 'service-welcome',
    phrase: 'Bom dia! Posso ajudar?',
    videoUrl: 'assets/videos/sinais/bom-dia-posso-ajudar.webm',
    vttUrl: 'assets/videos/sinais/bom-dia-posso-ajudar.vtt',
    posterUrl: 'assets/videos/sinais/poster-bom-dia-posso-ajudar.jpg',
    glossSummary: 'BOM DIA PODER AJUDAR?',
    featuredTutorConceptId: 'VERB_HELP',
    items: [
      makeDemoItem('GREETING_HELLO', 'BOM DIA', 'greeting_hello', {
        facialExpressionHint: 'QUESTION_RAISED_BROWS',
        clipUrl: '/api/clips/signs/BOM_DIA.glb',
      }),
      makeDemoItem('SIGN_PODER', 'PODER', 'poder', {
        facialExpressionHint: 'QUESTION_RAISED_BROWS',
        clipUrl: '/api/clips/signs/PODER.glb',
      }),
      makeDemoItem('VERB_HELP', 'AJUDAR', 'verb_help', {
        facialExpressionHint: 'QUESTION_RAISED_BROWS',
      }),
    ],
  },
  'preciso do seu documento por favor': {
    id: 'service-document',
    phrase: 'Preciso do seu documento, por favor',
    videoUrl: 'assets/videos/sinais/preciso-do-seu-documento.webm',
    vttUrl: 'assets/videos/sinais/preciso-do-seu-documento.vtt',
    posterUrl: 'assets/videos/sinais/poster-preciso-do-seu-documento.jpg',
    glossSummary: 'PRECISAR SEU DOCUMENTO POR_FAVOR',
    featuredTutorConceptId: 'GREETING_HELLO',
    items: [
      makeDemoItem('VERB_NEED', 'PRECISAR', 'verb_need'),
      makeDemoItem('SIGN_SEU', 'SEU', 'seu', { clipUrl: '/api/clips/signs/SEU.glb' }),
      makeDemoItem('SIGN_DOCUMENTO', 'DOCUMENTO', 'documento', {
        clipUrl: '/api/clips/signs/DOCUMENTO.glb',
      }),
      makeDemoItem('COURTESY_PLEASE', 'POR_FAVOR', 'courtesy_please', {
        facialExpressionHint: 'POLITE_SMILE',
      }),
    ],
  },
  'espere um momento por favor': {
    id: 'service-wait',
    phrase: 'Espere um momento, por favor',
    videoUrl: 'assets/videos/sinais/espere-um-momento.webm',
    vttUrl: 'assets/videos/sinais/espere-um-momento.vtt',
    posterUrl: 'assets/videos/sinais/poster-espere-um-momento.jpg',
    glossSummary: 'ESPERAR MOMENTO POR_FAVOR',
    featuredTutorConceptId: 'GREETING_HELLO',
    items: [
      makeDemoItem('VERB_WAIT', 'ESPERAR', 'verb_wait'),
      makeDemoItem('SIGN_MOMENTO', 'MOMENTO', 'momento', {
        clipUrl: '/api/clips/signs/MOMENTO.glb',
      }),
      makeDemoItem('COURTESY_PLEASE', 'POR_FAVOR', 'courtesy_please', {
        facialExpressionHint: 'POLITE_SMILE',
      }),
    ],
  },
  'seu documento esta pronto': {
    id: 'service-ready',
    phrase: 'Seu documento está pronto',
    videoUrl: 'assets/videos/sinais/seu-documento-esta-pronto.webm',
    vttUrl: 'assets/videos/sinais/seu-documento-esta-pronto.vtt',
    posterUrl: 'assets/videos/sinais/poster-seu-documento-esta-pronto.jpg',
    glossSummary: 'SEU DOCUMENTO PRONTO',
    featuredTutorConceptId: 'GREETING_HELLO',
    items: [
      makeDemoItem('SIGN_SEU', 'SEU', 'seu', { clipUrl: '/api/clips/signs/SEU.glb' }),
      makeDemoItem('SIGN_DOCUMENTO', 'DOCUMENTO', 'documento', {
        clipUrl: '/api/clips/signs/DOCUMENTO.glb',
      }),
      makeDemoItem('SIGN_PRONTO', 'PRONTO', 'pronto', { clipUrl: '/api/clips/signs/PRONTO.glb' }),
    ],
  },
  'ola onde fica o banheiro': {
    id: 'campus-bathroom',
    phrase: 'Olá, onde fica o banheiro?',
    videoUrl: 'assets/videos/sinais/ola-onde-fica-o-banheiro.webm',
    vttUrl: 'assets/videos/sinais/ola-onde-fica-o-banheiro.vtt',
    posterUrl: 'assets/videos/sinais/poster-ola-onde-fica-o-banheiro.jpg',
    glossSummary: 'OLÁ BANHEIRO ONDE?',
    featuredTutorConceptId: 'GREETING_HELLO',
    items: [
      makeDemoItem('GREETING_HELLO', 'OLÁ', 'greeting_hello'),
      makeDemoItem('NOUN_BATHROOM', 'BANHEIRO', 'noun_bathroom', {
        facialExpressionHint: 'QUESTION_RAISED_BROWS',
      }),
      makeDemoItem('SIGN_ONDE', 'ONDE', 'onde', {
        facialExpressionHint: 'QUESTION_RAISED_BROWS',
        clipUrl: '/api/clips/signs/ONDE.glb',
      }),
    ],
  },
  'sou aluno e preciso de ajuda na aula': {
    id: 'campus-class-help',
    phrase: 'Sou aluno e preciso de ajuda na aula',
    videoUrl: 'assets/videos/sinais/preciso-de-ajuda-na-aula.webm',
    vttUrl: 'assets/videos/sinais/preciso-de-ajuda-na-aula.vtt',
    posterUrl: 'assets/videos/sinais/poster-preciso-de-ajuda-na-aula.jpg',
    glossSummary: 'ALUNO PRECISAR AJUDAR',
    featuredTutorConceptId: 'VERB_HELP',
    items: [
      makeDemoItem('NOUN_STUDENT', 'ALUNO', 'noun_student', {
        validationStatus: 'PENDENTE_VALIDACAO',
      }),
      makeDemoItem('VERB_NEED', 'PRECISAR', 'verb_need', {
        validationStatus: 'PENDENTE_VALIDACAO',
      }),
      makeDemoItem('VERB_HELP', 'AJUDAR', 'verb_help'),
    ],
  },
  'quero agua por favor': {
    id: 'info-want-water',
    phrase: 'Quero água, por favor',
    videoUrl: 'assets/videos/sinais/quero-agua-por-favor.webm',
    vttUrl: 'assets/videos/sinais/quero-agua-por-favor.vtt',
    posterUrl: 'assets/videos/sinais/poster-quero-agua-por-favor.jpg',
    glossSummary: 'QUERER ÁGUA POR_FAVOR',
    featuredTutorConceptId: 'NOUN_WATER',
    items: [
      makeDemoItem('VERB_WANT', 'QUERER', 'verb_want'),
      makeDemoItem('NOUN_WATER', 'ÁGUA', 'noun_water'),
      makeDemoItem('COURTESY_PLEASE', 'POR_FAVOR', 'courtesy_please', {
        validationStatus: 'PENDENTE_VALIDACAO',
      }),
    ],
  },
  'nao quero agua': {
    id: 'info-not-want-water',
    phrase: 'Não quero água',
    videoUrl: 'assets/videos/sinais/nao-quero-agua.webm',
    vttUrl: 'assets/videos/sinais/nao-quero-agua.vtt',
    posterUrl: 'assets/videos/sinais/poster-nao-quero-agua.jpg',
    glossSummary: 'NÃO QUERER ÁGUA',
    featuredTutorConceptId: 'VERB_WANT',
    items: [
      makeDemoItem('RESPONSE_NO', 'NÃO', 'response_no', {
        facialExpressionHint: 'NEGATION_HEAD_SHAKE',
        validationStatus: 'PENDENTE_VALIDACAO',
      }),
      makeDemoItem('VERB_WANT', 'QUERER', 'verb_want', {
        facialExpressionHint: 'NEGATION_HEAD_SHAKE',
      }),
      makeDemoItem('NOUN_WATER', 'ÁGUA', 'noun_water'),
    ],
  },
  'eu te ajudo': {
    id: 'info-i-help-you',
    phrase: 'Eu te ajudo',
    videoUrl: 'assets/videos/sinais/eu-te-ajudo.webm',
    vttUrl: 'assets/videos/sinais/eu-te-ajudo.vtt',
    posterUrl: 'assets/videos/sinais/poster-eu-te-ajudo.jpg',
    glossSummary: 'AJUDAR (Eu → Você)',
    featuredTutorConceptId: 'VERB_HELP',
    items: [
      makeDemoItem('VERB_HELP', 'AJUDAR', 'verb_help', {
        directionalVector: '1S_TO_2S',
        clipUrl: '/api/clips/concepts/verb_help.glb?locale=LIBRAS-BR&direction=1S_TO_2S',
      }),
    ],
  },
};

export const LOCAL_REVIEWED_LIBRAS_VIDEOS: Readonly<
  Record<string, { videoUrl: string; vttUrl: string }>
> = Object.fromEntries(
  Object.entries(LOCAL_LIBRAS_DEMO_ENTRIES).map(([key, entry]) => [
    key,
    { videoUrl: entry.videoUrl, vttUrl: entry.vttUrl },
  ]),
);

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

export function findLocalLibrasDemo(
  phraseText: string,
  targetLocale = 'LIBRAS-BR',
): LocalLibrasDemoEntry | null {
  if (targetLocale !== 'LIBRAS-BR') {
    return null;
  }

  const entry = LOCAL_LIBRAS_DEMO_ENTRIES[normalizeComparablePhrase(phraseText)] ?? null;
  // A question cannot reuse a statement clip with the same words.
  if (phraseText.includes('?') && !entry?.phrase.includes('?')) {
    return null;
  }
  return entry;
}

export function resolveReviewedLibrasVideo(
  phraseText: string,
  targetLocale: string,
  serverVideoUrl?: string | null,
  serverVttUrl?: string | null,
): { videoUrl: string; vttUrl: string | null; posterUrl: string } | null {
  if (!targetLocale.startsWith('LIBRAS')) {
    return null;
  }

  if (serverVideoUrl) {
    const localMatch = findLocalLibrasDemo(phraseText, 'LIBRAS-BR');
    return {
      videoUrl: serverVideoUrl,
      vttUrl: serverVttUrl ?? null,
      posterUrl: localMatch?.posterUrl ?? 'assets/videos/sinais/poster-generico.svg',
    };
  }

  const local = findLocalLibrasDemo(phraseText, targetLocale);
  return local
    ? { videoUrl: local.videoUrl, vttUrl: local.vttUrl, posterUrl: local.posterUrl }
    : null;
}

export type { PhraseCatalogEntry };
