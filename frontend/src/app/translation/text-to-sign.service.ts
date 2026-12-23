import { inject, Injectable, InjectionToken } from '@angular/core';
import {
  expandPlaybackItemsToQueue,
  normalizeAsciiUpperLetters,
  QueuedClipItem,
} from '../avatar/animation-queue.controller';
import { buildHttpError } from '../config/http-error.utils';
import {
  TextToSignPlaybackItem,
  TextToSignRequest,
  TextToSignResponse,
} from './text-to-sign.contracts';

export type FetchFunction = typeof fetch;

export const SIGNBRIDGE_FETCH_FN = new InjectionToken<FetchFunction>('SIGNBRIDGE_FETCH_FN', {
  providedIn: 'root',
  factory: () => {
    if (typeof globalThis.fetch === 'function') {
      return globalThis.fetch.bind(globalThis);
    }
    return () => Promise.reject(new Error('Fetch API indisponível neste ambiente.'));
  },
});

/** More letters than this take longer to follow than the text takes to read. */
const MOST_SPELLED_LETTERS = 20;

/** What the avatar signs of a text: all of it or nothing, because half a sentence says something else. */
export interface SignSequence {
  queue: QueuedClipItem[];
  /** Words without a sign, spelled letter by letter. */
  spelled: readonly string[];
  /** Words without a sign that kept the text from being signed. */
  missing: readonly string[];
  /** What to ask when a word has more than one sign. */
  question: string | null;
}

/** Says to whoever wrote a text why the avatar does not sign it. */
export function reasonNotSigned({ missing, question }: SignSequence): string {
  if (question) return `O avatar não sabe qual sinal usar: ${question}`;
  if (!missing.length) return 'O avatar não tem todos os sinais desta frase.';
  return `O avatar não tem sinal para ${quoted(missing)}.`;
}

export function quoted(words: readonly string[]): string {
  return new Intl.ListFormat('pt-BR').format(words.map((word) => `“${word}”`));
}

const writtenAs = (item: TextToSignPlaybackItem) => item.preservedSurfaceText ?? item.gloss;

/** Words without a sign, when all that the answer left out can be spelled. */
function wordsToSpell(answer: TextToSignResponse, request: TextToSignRequest): readonly string[] {
  if (request.sourceLanguage !== 'pt-BR' || !request.targetSignLocale.startsWith('LIBRAS'))
    return [];
  const words = answer.items.filter((item) => item.tokenKind === 'UNCOVERED_TEXT').map(writtenAs);
  const letters = words.map(normalizeAsciiUpperLetters);
  return letters.every(Boolean) &&
    letters.join('').length <= MOST_SPELLED_LETTERS &&
    answer.untranslatedSpans?.every((word) => words.includes(word))
    ? words
    : [];
}

function spell(item: TextToSignPlaybackItem, locale: string): TextToSignPlaybackItem {
  const word = writtenAs(item);
  return {
    ...item,
    tokenKind: 'FINGERSPELLING_WORD',
    isFingerspelling: true,
    fingerspellingWord: word,
    letterClipUrls: [...normalizeAsciiUpperLetters(word).toLowerCase()].map(
      (letter) => `/api/clips/letters/${letter}.glb?locale=${encodeURIComponent(locale)}`,
    ),
  };
}

function hasMovement(item: TextToSignPlaybackItem): boolean {
  if (['UNCOVERED_TEXT', 'PRESERVED_NUMBER_TIME'].includes(item.tokenKind ?? '')) return false;
  if (!item.isFingerspelling) return !!item.clipUrl;
  const letters = normalizeAsciiUpperLetters(item.fingerspellingWord ?? item.gloss);
  return (
    letters.length > 0 &&
    item.letterClipUrls.length === letters.length &&
    item.letterClipUrls.every(Boolean)
  );
}

@Injectable({ providedIn: 'root' })
export class TextToSignService {
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);

  async translate(
    apiBaseUrl: string,
    request: TextToSignRequest,
    signal?: AbortSignal,
  ): Promise<TextToSignResponse> {
    const normalizedBase = apiBaseUrl.replace(/\/+$/, '');
    const endpoint = `${normalizedBase}/api/translate/text-to-sign`;

    const response = await this.fetchFn(endpoint, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
      },
      body: JSON.stringify(request),
      ...(signal ? { signal } : {}),
    });

    if (!response.ok) {
      throw await buildHttpError(response, 'Falha ao traduzir texto para sinais');
    }

    return (await response.json()) as TextToSignResponse;
  }

  async sequence(
    apiBaseUrl: string,
    request: TextToSignRequest,
    signal?: AbortSignal,
  ): Promise<SignSequence> {
    const answer = await this.translate(apiBaseUrl, request, signal);
    const question = answer.ambiguityPrompt?.question ?? null;
    const spelled = wordsToSpell(answer, request);
    const missing = question || spelled.length ? [] : (answer.untranslatedSpans ?? []);
    const items = spelled.length
      ? answer.items.map((item) =>
          item.tokenKind === 'UNCOVERED_TEXT' ? spell(item, answer.targetSignLocale) : item,
        )
      : answer.items;
    const complete =
      (answer.coverageStatus === 'COVERED' || spelled.length > 0) &&
      answer.targetSignLocale === request.targetSignLocale &&
      !question &&
      !missing.length &&
      items.every(hasMovement);
    return {
      queue: complete
        ? expandPlaybackItemsToQueue(
            items,
            apiBaseUrl,
            answer.crossFadeSeconds,
            answer.targetSignLocale,
          )
        : [],
      spelled,
      missing,
      question,
    };
  }
}
