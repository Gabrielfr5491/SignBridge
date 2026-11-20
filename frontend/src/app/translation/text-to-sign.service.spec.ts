import { TestBed } from '@angular/core/testing';
import { TextToSignResponse } from './text-to-sign.contracts';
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
});
