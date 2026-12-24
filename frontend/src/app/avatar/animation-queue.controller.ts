import { ARKIT_52_BLENDSHAPES, ARKIT_INDEX_BY_NAME } from '../contracts/arkit-blendshapes';
import { TextToSignPlaybackItem } from '../translation/text-to-sign.contracts';

export interface QueuedClipItem {
  id: string;
  label: string;
  conceptId: string;
  clipUrl: string;
  isFingerspelling: boolean;
  letter: string | null;
  directionalVector: string;
  facialExpressionHint: string | null;
  crossFadeSeconds: number;
  liveBlendshapes?: readonly number[];
}

export function normalizeAsciiUpperLetters(word: string): string {
  return word
    .trim()
    .normalize('NFD')
    .replace(/[\u0300-\u036f]/g, '')
    .toUpperCase()
    .replace(/[^A-Z]/g, '');
}

export function buildAbsoluteClipUrl(apiBaseUrl: string, pathOrUrl: string): string {
  if (/^https?:\/\//i.test(pathOrUrl)) {
    return pathOrUrl;
  }

  const normalizedBase = apiBaseUrl.replace(/\/+$/, '');
  const normalizedPath = pathOrUrl.startsWith('/') ? pathOrUrl : `/${pathOrUrl}`;
  return `${normalizedBase}${normalizedPath}`;
}

export function expandPlaybackItemsToQueue(
  items: readonly TextToSignPlaybackItem[],
  apiBaseUrl: string,
  crossFadeSeconds = 0.22,
  targetLocale?: string,
): QueuedClipItem[] {
  const queue: QueuedClipItem[] = [];
  let seq = 0;
  const localeQuery = targetLocale ? `?locale=${encodeURIComponent(targetLocale)}` : '';

  for (const item of items) {
    if (
      item.tokenKind === 'PRESERVED_NUMBER_TIME' ||
      item.tokenKind === 'UNCOVERED_TEXT' ||
      (!item.isFingerspelling && !item.clipUrl)
    ) {
      continue;
    }

    if (!item.isFingerspelling && item.clipUrl) {
      queue.push({
        id: `clip-${seq++}-${item.conceptId}`,
        label: item.gloss || item.conceptId,
        conceptId: item.conceptId,
        clipUrl: buildAbsoluteClipUrl(apiBaseUrl, item.clipUrl),
        isFingerspelling: false,
        letter: null,
        directionalVector: item.directionalVector,
        facialExpressionHint: item.facialExpressionHint,
        crossFadeSeconds,
      });
      continue;
    }

    const asciiWord = normalizeAsciiUpperLetters(item.fingerspellingWord ?? item.gloss);
    for (let idx = 0; idx < asciiWord.length; idx++) {
      const ch = asciiWord[idx];
      if (!ch) {
        continue;
      }

      const clipPath =
        item.letterClipUrls[idx] ?? `/api/clips/letters/${ch.toLowerCase()}.glb${localeQuery}`;
      queue.push({
        id: `clip-${seq++}-LETTER_${ch}`,
        label: `${asciiWord} · ${ch}`,
        conceptId: item.conceptId,
        clipUrl: buildAbsoluteClipUrl(apiBaseUrl, clipPath),
        isFingerspelling: true,
        letter: ch,
        directionalVector: item.directionalVector,
        facialExpressionHint: item.facialExpressionHint,
        crossFadeSeconds,
      });
    }
  }

  return queue;
}

function setBlendshape(weights: number[], name: string, value: number): void {
  const idx = ARKIT_INDEX_BY_NAME.get(name);
  if (idx !== undefined) {
    weights[idx] = Math.min(1, Math.max(0, value));
  }
}

export function mapFacialExpressionHintToBlendshapes(hint: string | null): number[] {
  const weights = new Array<number>(ARKIT_52_BLENDSHAPES.length).fill(0);
  if (!hint) {
    return weights;
  }

  switch (hint.trim().toUpperCase()) {
    case 'QUESTION_RAISED_BROWS':
      setBlendshape(weights, 'browInnerUp', 0.72);
      setBlendshape(weights, 'browOuterUpLeft', 0.68);
      setBlendshape(weights, 'browOuterUpRight', 0.68);
      setBlendshape(weights, 'eyeWideLeft', 0.35);
      setBlendshape(weights, 'eyeWideRight', 0.35);
      break;

    case 'QUESTION_FURROWED_BROWS':
    case 'ASL_WH_FURROWED_BROWS':
      setBlendshape(weights, 'browDownLeft', 0.7);
      setBlendshape(weights, 'browDownRight', 0.7);
      setBlendshape(weights, 'eyeSquintLeft', 0.28);
      setBlendshape(weights, 'eyeSquintRight', 0.28);
      break;

    case 'PAIN_BROW_FURROW':
      setBlendshape(weights, 'browDownLeft', 0.78);
      setBlendshape(weights, 'browDownRight', 0.78);
      setBlendshape(weights, 'eyeSquintLeft', 0.45);
      setBlendshape(weights, 'eyeSquintRight', 0.45);
      setBlendshape(weights, 'noseSneerLeft', 0.35);
      setBlendshape(weights, 'noseSneerRight', 0.35);
      setBlendshape(weights, 'mouthFrownLeft', 0.4);
      setBlendshape(weights, 'mouthFrownRight', 0.4);
      break;

    case 'NEGATION_HEAD_SHAKE':
      setBlendshape(weights, 'browDownLeft', 0.35);
      setBlendshape(weights, 'browDownRight', 0.35);
      setBlendshape(weights, 'mouthPressLeft', 0.42);
      setBlendshape(weights, 'mouthPressRight', 0.42);
      setBlendshape(weights, 'mouthFrownLeft', 0.28);
      setBlendshape(weights, 'mouthFrownRight', 0.28);
      break;

    case 'POLITE_SMILE':
      setBlendshape(weights, 'mouthSmileLeft', 0.55);
      setBlendshape(weights, 'mouthSmileRight', 0.55);
      setBlendshape(weights, 'cheekSquintLeft', 0.25);
      setBlendshape(weights, 'cheekSquintRight', 0.25);
      break;

    default:
      break;
  }

  return weights;
}

export class AnimationQueueController {
  private queue: QueuedClipItem[] = [];

  get size(): number {
    return this.queue.length;
  }

  replaceQueue(items: readonly QueuedClipItem[]): void {
    this.queue = [...items];
  }

  enqueue(items: readonly QueuedClipItem[]): void {
    this.queue.push(...items);
  }

  peek(count: number): readonly QueuedClipItem[] {
    return this.queue.slice(0, count);
  }

  takeNext(): QueuedClipItem | null {
    return this.queue.shift() ?? null;
  }

  clear(): void {
    this.queue = [];
  }
}
