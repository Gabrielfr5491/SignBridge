import { TestBed } from '@angular/core/testing';
import {
  TextToSignPlaybackItem,
  TextToSignRequest,
  TextToSignResponse,
} from './text-to-sign.contracts';
import { SIGNBRIDGE_FETCH_FN, TextToSignService } from './text-to-sign.service';

describe('TextToSignService', () => {
  it('posts JSON request to /api/translate/text-to-sign and returns parsed response', async () => {
    const mockPayload: TextToSignResponse = {
      normalizedInput: 'quero água',
      sourceLanguage: 'pt-BR',
      targetSignLocale: 'LIBRAS-BR',
      engine: 'RULE_BASED_FALLBACK',
      usedFallback: true,
      cacheHit: false,
      fallbackReason: 'not configured',
      crossFadeSeconds: 0.22,
      items: [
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
      ],
    };

    const fetchSpy = jest.fn(async () => {
      return {
        ok: true,
        status: 200,
        json: async () => mockPayload,
        text: async () => JSON.stringify(mockPayload),
      } as Response;
    });

    TestBed.configureTestingModule({
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchSpy }],
    });

    const service = TestBed.inject(TextToSignService);
    const result = await service.translate('http://127.0.0.1:5050/', {
      text: 'quero água',
      sourceLanguage: 'pt-BR',
      targetSignLocale: 'LIBRAS-BR',
    });

    expect(fetchSpy).toHaveBeenCalledTimes(1);
    expect(fetchSpy).toHaveBeenCalledWith(
      'http://127.0.0.1:5050/api/translate/text-to-sign',
      expect.objectContaining({
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
      }),
    );
    expect(result.items.map((i) => i.gloss)).toEqual(['QUERER', 'AGUA']);
  });

  it('throws descriptive error when API responds with HTTP error status', async () => {
    const fetchSpy = jest.fn(async () => {
      return {
        ok: false,
        status: 400,
        text: async () => 'Field text required',
      } as Response;
    });

    TestBed.configureTestingModule({
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchSpy }],
    });

    const service = TestBed.inject(TextToSignService);
    await expect(
      service.translate('http://127.0.0.1:5050', {
        text: '',
        sourceLanguage: 'pt-BR',
        targetSignLocale: 'LIBRAS-BR',
      }),
    ).rejects.toThrow('HTTP 400');
  });

  describe('sequence', () => {
    const sign = (gloss: string, change: Partial<TextToSignPlaybackItem> = {}) =>
      ({
        conceptId: gloss,
        gloss,
        isFingerspelling: false,
        fingerspellingWord: null,
        directionalVector: 'NONE',
        facialExpressionHint: null,
        validationStatus: 'PENDENTE_VALIDACAO',
        usedRegionalFallback: false,
        clipUrl: `/api/clips/signs/${gloss}.glb`,
        letterClipUrls: [],
        tokenKind: 'SIGN',
        ...change,
      }) satisfies TextToSignPlaybackItem;
    const spelled = (word: string, letters = word.length) =>
      sign(word, {
        isFingerspelling: true,
        fingerspellingWord: word,
        clipUrl: null,
        letterClipUrls: Array.from({ length: letters }, (_, i) => `/api/clips/letters/${i}.glb`),
      });

    const signsOf = (
      answer: Partial<TextToSignResponse>,
      request: Partial<TextToSignRequest> = {},
    ) => {
      TestBed.configureTestingModule({
        providers: [
          {
            provide: SIGNBRIDGE_FETCH_FN,
            useValue: async () => ({
              ok: true,
              json: async () => ({
                targetSignLocale: 'LIBRAS-BR',
                crossFadeSeconds: 0.22,
                coverageStatus: 'COVERED',
                untranslatedSpans: [],
                ambiguityPrompt: null,
                ...answer,
              }),
            }),
          },
        ],
      });
      return TestBed.inject(TextToSignService).sequence('http://api', {
        text: 'uma frase',
        sourceLanguage: 'pt-BR',
        targetSignLocale: 'LIBRAS-BR',
        ...request,
      });
    };

    it('gives every sign and letter of a text, in order', async () => {
      const { queue, missing } = await signsOf({ items: [sign('NOME'), spelled('ANA')] });
      expect(queue.map((clip) => clip.clipUrl)).toEqual([
        'http://api/api/clips/signs/NOME.glb',
        'http://api/api/clips/letters/0.glb',
        'http://api/api/clips/letters/1.glb',
        'http://api/api/clips/letters/2.glb',
      ]);
      expect(missing).toEqual([]);
    });

    const unknown = (word: string) =>
      sign(word, { clipUrl: null, tokenKind: 'UNCOVERED_TEXT', preservedSurfaceText: word });

    it('spells a word without a sign, as people do in Libras, and says which word it is', async () => {
      const { queue, spelled, missing } = await signsOf({
        coverageStatus: 'PARTIAL',
        untranslatedSpans: ['maçã'],
        items: [sign('PRECISAR'), unknown('maçã')],
      });
      expect(queue.map((clip) => clip.clipUrl.replace('http://api/api/clips/', ''))).toEqual([
        'signs/PRECISAR.glb',
        ...['m', 'a', 'c', 'a'].map((letter) => `letters/${letter}.glb?locale=LIBRAS-BR`),
      ]);
      expect(spelled).toEqual(['maçã']);
      expect(missing).toEqual([]);
    });

    it('leaves a text with too much to spell in writing, and says which words are missing', async () => {
      const words = ['provador', 'sacola', 'preencher'];
      expect(
        await signsOf({
          coverageStatus: 'PARTIAL',
          untranslatedSpans: words,
          items: [sign('PRECISAR'), ...words.map(unknown)],
        }),
      ).toEqual({ queue: [], spelled: [], missing: words, question: null });
    });

    it('does not spell what is not Portuguese, or a word that the answer left out', async () => {
      const answer = {
        coverageStatus: 'PARTIAL' as const,
        untranslatedSpans: ['where'],
        items: [unknown('where')],
      };
      expect((await signsOf(answer, { sourceLanguage: 'en-US' })).queue).toEqual([]);
      TestBed.resetTestingModule();
      expect((await signsOf({ ...answer, items: [sign('BANHEIRO')] })).missing).toEqual(['where']);
    });

    it('asks instead of guessing when a word has two signs', async () => {
      const ambiguityPrompt = {
        term: 'banco',
        question: 'Banco financeiro ou banco para sentar?',
        options: [],
      };
      expect(
        await signsOf({
          coverageStatus: 'AMBIGUOUS',
          untranslatedSpans: ['banco'],
          ambiguityPrompt,
          items: [],
        }),
      ).toEqual({ queue: [], spelled: [], missing: [], question: ambiguityPrompt.question });
    });

    it.each<[string, Partial<TextToSignResponse>]>([
      ['a sign without its movement', { items: [sign('NOME', { clipUrl: null })] }],
      [
        'a number that stayed as text',
        { items: [sign('14h', { tokenKind: 'PRESERVED_NUMBER_TIME' })] },
      ],
      ['a name with a letter missing', { items: [spelled('ANA', 2)] }],
      ['another sign language', { items: [sign('NOME')], targetSignLocale: 'ASL-US' }],
      [
        'an answer that does not say what it covers',
        { items: [sign('NOME')], coverageStatus: undefined },
      ],
      ['nothing', { items: [] }],
    ])('does not sign %s', async (_, answer) => {
      expect((await signsOf(answer)).queue).toEqual([]);
    });
  });
});
