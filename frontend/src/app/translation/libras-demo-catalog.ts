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

/** `signName` é o nome no dicionário do avatar, quando a legenda não diz qual dos sinais é. */
function sign(
  conceptId: string,
  gloss: string,
  signName: string = gloss,
  facialExpressionHint = 'NEUTRAL',
): TextToSignPlaybackItem {
  return {
    conceptId,
    gloss,
    isFingerspelling: false,
    fingerspellingWord: null,
    directionalVector: 'NONE',
    facialExpressionHint,
    validationStatus: 'PENDENTE_VALIDACAO',
    usedRegionalFallback: false,
    clipUrl: `/api/clips/signs/${encodeURIComponent(signName)}.glb`,
    letterClipUrls: [],
  };
}

function demo(
  id: string,
  phrase: string,
  file: string,
  featuredTutorConceptId: string,
  items: readonly TextToSignPlaybackItem[],
): LocalLibrasDemoEntry {
  return {
    id,
    phrase,
    videoUrl: `assets/videos/sinais/${file}.webm`,
    vttUrl: `assets/videos/sinais/${file}.vtt`,
    posterUrl: `assets/videos/sinais/poster-${file}.jpg`,
    glossSummary: items.map((item) => item.gloss).join(' '),
    featuredTutorConceptId,
    items,
  };
}

const PLEASE = sign('COURTESY_PLEASE', 'POR FAVOR', 'POR_FAVOR', 'POLITE_SMILE');

/** Os sinais são os que o tradutor do site dá para cada frase. */
export const LOCAL_LIBRAS_DEMO_ENTRIES: Readonly<Record<string, LocalLibrasDemoEntry>> = {
  'bom dia posso ajudar': demo(
    'service-welcome',
    'Bom dia! Posso ajudar?',
    'bom-dia-posso-ajudar',
    'VERB_HELP',
    [
      sign('SIGN_BOMDIA', 'BOM DIA', 'BOM_DIA'),
      sign('SIGN_PODER', 'PODER', 'PODER', 'QUESTION_RAISED_BROWS'),
      sign('SIGN_AJUDAR', 'EU AJUDAR VOCÊ', '1S_AJUDAR_2S', 'QUESTION_RAISED_BROWS'),
    ],
  ),
  'preciso do seu documento por favor': demo(
    'service-document',
    'Preciso do seu documento, por favor',
    'preciso-do-seu-documento',
    'GREETING_HELLO',
    [
      sign('VERB_NEED', 'PRECISAR'),
      sign('SIGN_SEU', 'SEU'),
      sign('SIGN_DOCUMENTO', 'DOCUMENTO', 'DOCUMENTO&IDENTIDADE'),
      PLEASE,
    ],
  ),
  'espere um momento por favor': demo(
    'service-wait',
    'Espere um momento, por favor',
    'espere-um-momento',
    'GREETING_HELLO',
    [sign('VERB_WAIT', 'ESPERAR'), sign('SIGN_MOMENTO', 'MOMENTO'), PLEASE],
  ),
  'seu documento esta pronto': demo(
    'service-ready',
    'Seu documento está pronto',
    'seu-documento-esta-pronto',
    'GREETING_HELLO',
    [
      sign('SIGN_SEU', 'SEU'),
      sign('SIGN_DOCUMENTO', 'DOCUMENTO', 'DOCUMENTO&PAPEL'),
      sign('SIGN_PRONTO', 'PRONTO'),
    ],
  ),
  'ola onde fica o banheiro': demo(
    'campus-bathroom',
    'Olá, onde fica o banheiro?',
    'ola-onde-fica-o-banheiro',
    'GREETING_HELLO',
    [
      sign('GREETING_HELLO', 'OLÁ', 'OLÁ', 'POLITE_SMILE'),
      sign('SIGN_ONDE', 'ONDE', 'ONDE', 'QUESTION_FURROWED_BROWS'),
      sign('NOUN_BATHROOM', 'BANHEIRO', 'BANHEIRO', 'QUESTION_FURROWED_BROWS'),
    ],
  ),
  'sou aluno e preciso de ajuda na aula': demo(
    'campus-class-help',
    'Sou aluno e preciso de ajuda na aula',
    'preciso-de-ajuda-na-aula',
    'VERB_HELP',
    [
      sign('NOUN_STUDENT', 'ALUNO'),
      sign('VERB_NEED', 'PRECISAR'),
      sign('VERB_HELP', 'AJUDAR'),
      sign('SIGN_AULA', 'AULA'),
    ],
  ),
  'quero agua por favor': demo(
    'info-want-water',
    'Quero água, por favor',
    'quero-agua-por-favor',
    'NOUN_WATER',
    [sign('PRONOUN_I', 'EU'), sign('VERB_WANT', 'QUERER'), sign('NOUN_WATER', 'ÁGUA'), PLEASE],
  ),
  'nao quero agua': demo('info-not-want-water', 'Não quero água', 'nao-quero-agua', 'VERB_WANT', [
    sign('SIGN_NAO_QUERER', 'NÃO QUERER', 'NÃO_QUERER', 'NEGATION_HEAD_SHAKE'),
    sign('NOUN_WATER', 'ÁGUA'),
  ]),
  'eu te ajudo': demo('info-i-help-you', 'Eu te ajudo', 'eu-te-ajudo', 'VERB_HELP', [
    sign('SIGN_AJUDAR', 'EU AJUDAR VOCÊ', '1S_AJUDAR_2S'),
  ]),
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
