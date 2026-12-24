import { ARKIT_INDEX_BY_NAME } from '../contracts/arkit-blendshapes';
import { TextToSignPlaybackItem } from '../translation/text-to-sign.contracts';
import {
  AnimationQueueController,
  expandPlaybackItemsToQueue,
  mapFacialExpressionHintToBlendshapes,
  normalizeAsciiUpperLetters,
} from './animation-queue.controller';

describe('animation-queue.controller', () => {
  it('expands known concepts and OOV words into ordered clip and A-Z fingerspelling URLs', () => {
    const items: TextToSignPlaybackItem[] = [
      {
        conceptId: 'VERB_WANT',
        gloss: 'QUERER',
        isFingerspelling: false,
        fingerspellingWord: null,
        directionalVector: 'NONE',
        facialExpressionHint: 'NEUTRAL',
        validationStatus: 'PENDENTE_VALIDACAO',
        usedRegionalFallback: false,
        clipUrl: '/api/clips/concepts/verb_want.glb',
        letterClipUrls: [],
      },
      {
        conceptId: 'NOUN_WATER',
        gloss: 'AGUA',
        isFingerspelling: false,
        fingerspellingWord: null,
        directionalVector: 'NONE',
        facialExpressionHint: 'NEUTRAL',
        validationStatus: 'PENDENTE_VALIDACAO',
        usedRegionalFallback: false,
        clipUrl: '/api/clips/concepts/noun_water.glb',
        letterClipUrls: [],
      },
      {
        conceptId: 'FINGERSPELLING',
        gloss: 'GABRIEL',
        isFingerspelling: true,
        fingerspellingWord: 'GABRIEL',
        directionalVector: 'NONE',
        facialExpressionHint: 'NEUTRAL',
        validationStatus: 'PENDENTE_VALIDACAO',
        usedRegionalFallback: false,
        clipUrl: null,
        letterClipUrls: [
          '/api/clips/letters/g.glb',
          '/api/clips/letters/a.glb',
          '/api/clips/letters/b.glb',
          '/api/clips/letters/r.glb',
          '/api/clips/letters/i.glb',
          '/api/clips/letters/e.glb',
          '/api/clips/letters/l.glb',
        ],
      },
    ];

    const expanded = expandPlaybackItemsToQueue(items, 'http://127.0.0.1:5050/');

    expect(expanded).toHaveLength(9);
    expect(expanded[0]?.clipUrl).toBe('http://127.0.0.1:5050/api/clips/concepts/verb_want.glb');
    expect(expanded[1]?.clipUrl).toBe('http://127.0.0.1:5050/api/clips/concepts/noun_water.glb');
    expect(expanded.slice(2).map((c) => c.letter)).toEqual(['G', 'A', 'B', 'R', 'I', 'E', 'L']);
    expect(expanded[2]?.clipUrl).toBe('http://127.0.0.1:5050/api/clips/letters/g.glb');
    expect(expanded[8]?.clipUrl).toBe('http://127.0.0.1:5050/api/clips/letters/l.glb');
    expect(expanded.every((c) => c.crossFadeSeconds === 0.22)).toBe(true);
  });

  it('strips diacritics and builds fallback letter URLs when fingerspelling item omits letterClipUrls', () => {
    expect(normalizeAsciiUpperLetters('João!')).toBe('JOAO');

    const expanded = expandPlaybackItemsToQueue(
      [
        {
          conceptId: 'FINGERSPELLING',
          gloss: 'João',
          isFingerspelling: true,
          fingerspellingWord: 'João',
          directionalVector: 'NONE',
          facialExpressionHint: 'NEUTRAL',
          validationStatus: 'PENDENTE_VALIDACAO',
          usedRegionalFallback: false,
          clipUrl: null,
          letterClipUrls: [],
        },
      ],
      'http://127.0.0.1:5050',
    );

    expect(expanded.map((c) => c.letter)).toEqual(['J', 'O', 'A', 'O']);
    expect(expanded.map((c) => c.clipUrl)).toEqual([
      'http://127.0.0.1:5050/api/clips/letters/j.glb',
      'http://127.0.0.1:5050/api/clips/letters/o.glb',
      'http://127.0.0.1:5050/api/clips/letters/a.glb',
      'http://127.0.0.1:5050/api/clips/letters/o.glb',
    ]);
  });

  it('maps facial expression hints to valid 52-element ARKit weights in [0, 1]', () => {
    const questionWeights = mapFacialExpressionHintToBlendshapes('QUESTION_RAISED_BROWS');
    expect(questionWeights).toHaveLength(52);
    expect(questionWeights.every((v) => v >= 0 && v <= 1)).toBe(true);
    expect(questionWeights[ARKIT_INDEX_BY_NAME.get('browInnerUp')!]).toBeGreaterThan(0.5);

    const neutralWeights = mapFacialExpressionHintToBlendshapes('NEUTRAL');
    expect(neutralWeights).toHaveLength(52);
    expect(neutralWeights.every((v) => v === 0)).toBe(true);
  });

  it.each(['QUESTION_FURROWED_BROWS', 'ASL_WH_FURROWED_BROWS'])(
    'furrows the brows for %s, asked with "qual" or "onde"',
    (hint) => {
      const weights = mapFacialExpressionHintToBlendshapes(hint);

      expect(weights[ARKIT_INDEX_BY_NAME.get('browDownLeft')!]).toBeGreaterThan(0.5);
      expect(weights[ARKIT_INDEX_BY_NAME.get('browInnerUp')!]).toBe(0);
    },
  );

  it('manages FIFO queue operations cleanly', () => {
    const controller = new AnimationQueueController();
    const clips = expandPlaybackItemsToQueue(
      [
        {
          conceptId: 'GREETING_HELLO',
          gloss: 'OLA',
          isFingerspelling: false,
          fingerspellingWord: null,
          directionalVector: 'NONE',
          facialExpressionHint: 'POLITE_SMILE',
          validationStatus: 'PENDENTE_VALIDACAO',
          usedRegionalFallback: false,
          clipUrl: '/api/clips/concepts/greeting_hello.glb',
          letterClipUrls: [],
        },
      ],
      'http://127.0.0.1:5050',
    );

    controller.replaceQueue(clips);
    expect(controller.size).toBe(1);
    expect(controller.peek(1)[0]?.conceptId).toBe('GREETING_HELLO');
    expect(controller.takeNext()?.conceptId).toBe('GREETING_HELLO');
    expect(controller.size).toBe(0);
    expect(controller.takeNext()).toBeNull();
  });
});
