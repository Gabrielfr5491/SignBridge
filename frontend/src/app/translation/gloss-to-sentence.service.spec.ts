import { TestBed } from '@angular/core/testing';
import { GlossToSentenceResponse } from './gloss-to-sentence.contracts';
import { GlossToSentenceService } from './gloss-to-sentence.service';
import { SIGNBRIDGE_FETCH_FN } from './text-to-sign.service';

describe('GlossToSentenceService', () => {
  it('posts gloss tokens to /api/translate/gloss-to-sentence and returns refined sentence', async () => {
    const mockPayload: GlossToSentenceResponse = {
      sentence: 'Eu te ajudo.',
      targetLanguage: 'pt-BR',
      sourceSignLocale: 'LIBRAS-BR',
      engine: 'RULE_BASED_FALLBACK',
      usedFallback: true,
      cacheHit: false,
      fallbackReason: null,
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

    const service = TestBed.inject(GlossToSentenceService);
    const response = await service.synthesize('http://127.0.0.1:5050/', {
      tokens: [
        {
          conceptId: 'VERB_HELP',
          gloss: 'AJUDAR',
          directionalVector: '1S_TO_2S',
          facialExpressionHint: 'NEUTRAL',
        },
      ],
      sourceSignLocale: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
    });

    expect(fetchSpy).toHaveBeenCalledWith(
      'http://127.0.0.1:5050/api/translate/gloss-to-sentence',
      expect.objectContaining({
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
      }),
    );
    expect(response.sentence).toBe('Eu te ajudo.');
  });

  it('ends a stalled example request so the panel can use its local fallback', async () => {
    jest.useFakeTimers();
    try {
      const fetchSpy = jest.fn(
        (_input: RequestInfo | URL, init?: RequestInit) =>
          new Promise<Response>((_resolve, reject) => {
            init?.signal?.addEventListener('abort', () => reject(new Error('Aborted')));
          }),
      );
      TestBed.configureTestingModule({
        providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchSpy }],
      });
      const service = TestBed.inject(GlossToSentenceService);
      const result = service.synthesize('http://127.0.0.1:5050', {
        tokens: [],
        sourceSignLocale: 'LIBRAS-BR',
        targetLanguage: 'pt-BR',
      });
      const resultAssertion = expect(result).rejects.toThrow('Aborted');
      jest.advanceTimersByTime(6000);
      await resultAssertion;
    } finally {
      jest.useRealTimers();
    }
  });

  it('throws descriptive error when API responds with HTTP error', async () => {
    const fetchSpy = jest.fn(async () => {
      return {
        ok: false,
        status: 400,
        text: async () => 'tokens required',
      } as Response;
    });

    TestBed.configureTestingModule({
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchSpy }],
    });

    const service = TestBed.inject(GlossToSentenceService);
    await expect(
      service.synthesize('http://127.0.0.1:5050', {
        tokens: [],
        sourceSignLocale: 'LIBRAS-BR',
        targetLanguage: 'pt-BR',
      }),
    ).rejects.toThrow('HTTP 400');
  });
});
