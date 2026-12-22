import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { UnifiedTranslationResult } from '../contracts/holistic.contracts';
import { GlossToSentenceResponse } from './gloss-to-sentence.contracts';
import { SIGNBRIDGE_FETCH_FN } from './text-to-sign.service';
import { Via1PanelComponent } from './via1-panel.component';

describe('Via1PanelComponent', () => {
  it('shows provisional gloss then resolves refined Portuguese and English sentences asynchronously', async () => {
    const fetchMock = jest.fn(async (_input: RequestInfo | URL, init?: RequestInit) => {
      const body = JSON.parse(String(init?.body ?? '{}')) as { targetLanguage?: string };
      const sentence = body.targetLanguage === 'en-US' ? 'I help you.' : 'Eu te ajudo.';
      const payload: GlossToSentenceResponse = {
        sentence,
        targetLanguage: body.targetLanguage ?? 'pt-BR',
        sourceSignLocale: 'LIBRAS-BR',
        engine: 'RULE_BASED_FALLBACK',
        usedFallback: true,
        cacheHit: false,
        fallbackReason: null,
      };

      return {
        ok: true,
        status: 200,
        json: async () => payload,
        text: async () => JSON.stringify(payload),
      } as Response;
    });

    await TestBed.configureTestingModule({
      imports: [Via1PanelComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();

    const fixture = TestBed.createComponent(Via1PanelComponent);
    fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
    const emittedSubtitles: string[] = [];
    fixture.componentInstance.subtitleEmitted.subscribe((msg) => emittedSubtitles.push(msg));
    fixture.detectChanges();

    const helpBtn = fixture.nativeElement.querySelector(
      '[data-testid="via1-demo-help-1s2s"]',
    ) as HTMLButtonElement;
    helpBtn.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(
      fixture.nativeElement
        .querySelector('[data-testid="via1-provisional-gloss"]')
        ?.textContent?.trim(),
    ).toBe('AJUDAR');
    expect(
      fixture.nativeElement
        .querySelector('[data-testid="via1-directional-vector"]')
        ?.textContent?.trim(),
    ).toBe('1S_TO_2S');
    expect(
      fixture.nativeElement
        .querySelector('[data-testid="via1-refined-sentence"]')
        ?.textContent?.trim(),
    ).toBe('Eu te ajudo.');
    expect(emittedSubtitles).toContain('Via 1 (provisório): AJUDAR');
    expect(emittedSubtitles).toContain('Via 1 (pt-BR): Eu te ajudo.');

    const langSelect = fixture.nativeElement.querySelector(
      '[data-testid="via1-target-lang"]',
    ) as HTMLSelectElement;
    langSelect.value = 'en-US';
    langSelect.dispatchEvent(new Event('change'));
    helpBtn.click();
    await fixture.whenStable();
    fixture.detectChanges();

    expect(
      fixture.nativeElement
        .querySelector('[data-testid="via1-refined-sentence"]')
        ?.textContent?.trim(),
    ).toBe('I help you.');
  });

  it('reacts to streaming provisional and final SignalR updates via liveUpdate input', async () => {
    const liveSignal = signal<UnifiedTranslationResult | null>(null);

    await TestBed.configureTestingModule({
      imports: [Via1PanelComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(Via1PanelComponent);
    fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
    fixture.componentRef.setInput('liveUpdate', liveSignal());
    fixture.detectChanges();

    fixture.componentRef.setInput('liveUpdate', {
      sessionId: 'sess-live',
      timestampMs: 1000,
      conceptId: 'VERB_HELP',
      provisionalGloss: 'AJUDAR',
      refinedSentence: null,
      sourceLanguage: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
      directionalVector: '2S_TO_1S',
      confidence: 0.96,
      isFinal: false,
    });
    fixture.detectChanges();

    expect(
      fixture.nativeElement
        .querySelector('[data-testid="via1-provisional-gloss"]')
        ?.textContent?.trim(),
    ).toBe('AJUDAR');
    expect(
      fixture.nativeElement
        .querySelector('[data-testid="via1-refined-sentence"]')
        ?.textContent?.trim(),
    ).toBe('Refinando frase...');

    fixture.componentRef.setInput('liveUpdate', {
      sessionId: 'sess-live',
      timestampMs: 1000,
      conceptId: 'VERB_HELP',
      provisionalGloss: 'AJUDAR',
      refinedSentence: 'Você me ajuda.',
      sourceLanguage: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
      directionalVector: '2S_TO_1S',
      confidence: 0.96,
      isFinal: true,
    });
    fixture.detectChanges();

    expect(
      fixture.nativeElement
        .querySelector('[data-testid="via1-refined-sentence"]')
        ?.textContent?.trim(),
    ).toBe('Você me ajuda.');
    expect(
      fixture.nativeElement
        .querySelector('[data-testid="via1-directional-vector"]')
        ?.textContent?.trim(),
    ).toBe('2S_TO_1S');
  });

  it('displays camera honesty states and allows editing draft before confirming', async () => {
    await TestBed.configureTestingModule({
      imports: [Via1PanelComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(Via1PanelComponent);
    fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
    fixture.componentRef.setInput('cameraStatus', {
      state: 'HANDS_OUT_OF_FRAME',
      message: 'Mãos fora do quadro',
      confidence: 0,
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="via1-recognition-state"]')?.textContent?.trim()).toBe(
      'Mãos fora do quadro',
    );

    fixture.componentRef.setInput('cameraStatus', {
      state: 'UNRECOGNIZED_SIGN',
      message: 'Não reconheci este sinal',
      confidence: 0.28,
    });
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="via1-recognition-state"]')?.textContent?.trim()).toBe(
      'Não reconheci este sinal',
    );

    const draftInput = el.querySelector('[data-testid="via1-draft-input"]') as HTMLInputElement;
    draftInput.value = 'Não quero água.';
    draftInput.dispatchEvent(new Event('input'));
    fixture.detectChanges();

    const confirm = el.querySelector('[data-testid="via1-confirm-btn"]') as HTMLButtonElement;
    confirm.click();
    confirm.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.confirmedMessages()).toHaveLength(1);
    expect(confirm.disabled).toBe(true);

    expect(el.querySelector('[data-testid="via1-confirmed-list"]')?.textContent).toContain(
      'Não quero água.',
    );
  });
});

describe('continuous local conversation', () => {
  it('accumulates distinct final camera fragments, refuses uncertain results, and keeps manual edits', async () => {
    await TestBed.configureTestingModule({ imports: [Via1PanelComponent] }).compileComponents();
    const fixture = TestBed.createComponent(Via1PanelComponent);
    fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
    fixture.componentRef.setInput('startInConversation', true);
    fixture.detectChanges();
    const panel = fixture.componentInstance;
    const update = (id: number, sentence: string, confidence = 0.96, final = true) => {
      fixture.componentRef.setInput('liveUpdate', {
        sessionId: 'camera-session',
        sequenceId: id,
        timestampMs: id * 100,
        conceptId: 'VERB_HELP',
        provisionalGloss: 'AJUDAR',
        refinedSentence: sentence,
        sourceLanguage: 'LIBRAS-BR',
        targetLanguage: 'pt-BR',
        directionalVector: null,
        confidence,
        isFinal: final,
        isLowConfidence: confidence < 0.65,
      });
      fixture.detectChanges();
    };
    update(1, 'Eu preciso de ajuda.', 0.96, false);
    expect(panel.draftSentence()).toBe('');
    update(1, 'Eu preciso de ajuda.');
    update(2, 'Eu quero água.');
    update(2, 'Eu quero água.');
    update(3, 'Outro significado incorreto.', 0.3);
    expect(panel.draftSentence()).toBe('Eu preciso de ajuda. Eu quero água.');
    expect(panel.collectedSegments()).toBe(2);
    const draft = fixture.nativeElement.querySelector(
      '[data-testid="via1-draft-input"]',
    ) as HTMLTextAreaElement;
    draft.value = 'Preciso de água, por favor.';
    draft.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    update(4, 'Obrigado.');
    expect(panel.draftSentence()).toBe('Preciso de água, por favor.');
    expect(panel.pendingSegments()).toHaveLength(1);
    expect(panel.canConfirm()).toBe(false);
    panel.addPendingSegment(panel.pendingSegments()[0].key);
    expect(panel.draftSentence()).toBe('Preciso de água, por favor. Obrigado.');
    panel.confirmDraft(false);
    expect(panel.confirmedMessages()[0].text).toBe('Preciso de água, por favor. Obrigado.');
    update(4, 'Obrigado.');
    expect(panel.draftSentence()).toBe('');
    update(5, 'Sim.');
    panel.confirmDraft(false);
    expect(panel.confirmedMessages().map((m) => m.turn)).toEqual([2, 1]);
  });
});

it('refines a multi-sign draft only on request, and does not overwrite the original until selected', async () => {
  const fetchMock = jest.fn(
    async () =>
      ({
        ok: true,
        json: async () => ({
          sentence: 'Eu quero água.',
          sourceSignLocale: 'LIBRAS-BR',
          targetLanguage: 'pt-BR',
          engine: 'RULE_BASED_FALLBACK',
          usedFallback: true,
          cacheHit: false,
        }),
      }) as Response,
  );
  await TestBed.configureTestingModule({
    imports: [Via1PanelComponent],
    providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
  }).compileComponents();
  const fixture = TestBed.createComponent(Via1PanelComponent);
  fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
  fixture.componentRef.setInput('startInConversation', true);
  fixture.detectChanges();
  for (const [id, conceptId, gloss, sentence] of [
    [1, 'VERB_WANT', 'QUERER', 'Quero.'],
    [2, 'NOUN_WATER', 'AGUA', 'Água.'],
  ] as const) {
    fixture.componentRef.setInput('liveUpdate', {
      sessionId: 'sess',
      sequenceId: id,
      timestampMs: id * 100,
      conceptId,
      provisionalGloss: gloss,
      refinedSentence: sentence,
      sourceLanguage: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
      directionalVector: 'NONE',
      confidence: 0.96,
      isFinal: true,
      tokenCount: 1,
    });
    fixture.detectChanges();
  }
  const panel = fixture.componentInstance;
  expect(panel.draftSentence()).toBe('Quero. Água.');
  expect(panel.canReviewWhole()).toBe(true);
  expect(fetchMock).not.toHaveBeenCalled();
  await panel.reviewWholeSentence();
  fixture.detectChanges();
  expect(panel.sentenceSuggestion()).toBe('Eu quero água.');
  expect(panel.draftSentence()).toBe('Quero. Água.');
  panel.useWholeSentenceSuggestion();
  expect(panel.draftSentence()).toBe('Eu quero água.');
  expect(panel.confirmedMessages()).toHaveLength(0);
});

it('uses cumulative server windows rather than repeating growing sentences and preserves manual edits', async () => {
  await TestBed.configureTestingModule({ imports: [Via1PanelComponent] }).compileComponents();
  const fixture = TestBed.createComponent(Via1PanelComponent);
  fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
  fixture.componentRef.setInput('startInConversation', true);
  fixture.detectChanges();
  const panel = fixture.componentInstance;
  const push = (
    sequenceId: number,
    tokenCount: number,
    refinedSentence: string,
    confidence = 0.96,
  ) => {
    fixture.componentRef.setInput('liveUpdate', {
      sessionId: 'session-real',
      timestampMs: sequenceId * 100,
      sequenceId,
      tokenCount,
      conceptId: 'VERB_WANT',
      provisionalGloss: 'QUERER AGUA',
      refinedSentence,
      sourceLanguage: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
      directionalVector: null,
      confidence,
      isLowConfidence: confidence < 0.7,
      isFinal: true,
    });
    fixture.detectChanges();
  };
  push(1, 1, 'Eu quero.');
  push(2, 2, 'Eu quero água.');
  expect(panel.draftSentence()).toBe('Eu quero água.');
  push(3, 1, 'Obrigado.');
  expect(panel.draftSentence()).toBe('Eu quero água. Obrigado.');
  push(5, 3, 'Obrigado pela ajuda.');
  push(4, 2, 'Obrigado pela.');
  expect(panel.draftSentence()).toBe('Eu quero água. Obrigado pela ajuda.');
  panel.useQuickMessage('Quero água, obrigado.');
  push(6, 4, 'Obrigado pela sua ajuda.');
  push(7, 5, 'Obrigado pela sua ajuda hoje.');
  expect(panel.pendingSegments()).toHaveLength(1);
  expect(panel.pendingSegments()[0].replacesDraft).toBe(true);
  expect(panel.draftSentence()).toBe('Quero água, obrigado.');
  expect(panel.canConfirm()).toBe(false);
  panel.discardPendingSegment(panel.pendingSegments()[0].key);
  push(8, 1, 'Não sei.', 0.55);
  push(9, 2, 'Não sei o caminho.');
  expect(panel.pendingSegments()).toHaveLength(0);
  expect(panel.draftSentence()).toBe('Quero água, obrigado.');
  const turn = jest.fn();
  panel.recognitionTurnEnded.subscribe(turn);
  panel.confirmDraft(false);
  expect(turn).toHaveBeenCalledTimes(1);
});

it('keeps the draft when grammar review marks a response as uncertain', async () => {
  const fetchMock = jest.fn(
    async () =>
      ({
        ok: true,
        json: async () => ({
          sentence: 'Eu quero água.',
          sourceSignLocale: 'LIBRAS-BR',
          targetLanguage: 'pt-BR',
          engine: 'REVIEW_REQUIRED',
          requiresReview: true,
          reviewReason: 'UNCONFIRMED_NEGATION_CUE',
        }),
      }) as Response,
  );
  await TestBed.configureTestingModule({
    imports: [Via1PanelComponent],
    providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
  }).compileComponents();
  const fixture = TestBed.createComponent(Via1PanelComponent);
  fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
  fixture.componentRef.setInput('startInConversation', true);
  fixture.detectChanges();
  const panel = fixture.componentInstance;
  for (const [sequenceId, conceptId, provisionalGloss, refinedSentence] of [
    [1, 'VERB_WANT', 'QUERER', 'Quero.'],
    [2, 'NOUN_WATER', 'AGUA', 'Água.'],
  ] as const) {
    fixture.componentRef.setInput('liveUpdate', {
      sessionId: 'review',
      sequenceId,
      tokenCount: 1,
      timestampMs: sequenceId * 100,
      conceptId,
      provisionalGloss,
      refinedSentence,
      sourceLanguage: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
      directionalVector: null,
      confidence: 0.96,
      isFinal: true,
    });
    fixture.detectChanges();
  }
  await panel.reviewWholeSentence();
  expect(panel.sentenceSuggestion()).toBeNull();
  expect(panel.draftSentence()).toBe('Quero. Água.');
  expect(panel.confirmedMessages()).toHaveLength(0);
});

it('rearms camera recognition without losing a current conversation draft', async () => {
  await TestBed.configureTestingModule({ imports: [Via1PanelComponent] }).compileComponents();
  const fixture = TestBed.createComponent(Via1PanelComponent);
  fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
  fixture.componentRef.setInput('startInConversation', true);
  fixture.componentRef.setInput('isRealCapture', true);
  fixture.detectChanges();
  const panel = fixture.componentInstance;
  const reset = jest.fn();
  panel.recognitionTurnEnded.subscribe(reset);
  const push = (sessionId: string, sequenceId: number, refinedSentence: string) => {
    fixture.componentRef.setInput('liveUpdate', {
      sessionId,
      sequenceId,
      tokenCount: 1,
      timestampMs: sequenceId * 100,
      conceptId: 'VERB_HELP',
      provisionalGloss: 'AJUDAR',
      refinedSentence,
      sourceLanguage: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
      directionalVector: null,
      confidence: 0.96,
      isFinal: true,
    });
    fixture.detectChanges();
  };
  push('first', 1, 'Olá.');
  (
    fixture.nativeElement.querySelector('[data-testid="via1-next-sign"]') as HTMLButtonElement
  ).click();
  fixture.detectChanges();
  expect(reset).toHaveBeenCalledTimes(1);
  expect(panel.draftSentence()).toBe('Olá.');
  expect(panel.previewOrigin()).toBeNull();
  expect(panel.recognitionState()).toBe('IDLE');
  fixture.componentRef.setInput('cameraStatus', {
    state: 'DETECTING_SIGN',
    message: 'Detectando novo sinal',
    confidence: 0,
  });
  fixture.detectChanges();
  expect(panel.recognitionState()).toBe('DETECTING_SIGN');
  push('second', 2, 'Água.');
  expect(panel.draftSentence()).toBe('Olá. Água.');
  expect(panel.confirmedMessages()).toHaveLength(0);
});

it('reviews a complete camera snapshot even when intermediate finals were cancelled', async () => {
  const fetchMock = jest.fn<Promise<Response>, [RequestInfo | URL, RequestInit?]>(
    async () =>
      ({
        ok: true,
        json: async () => ({
          sentence: 'Eu quero água.',
          sourceSignLocale: 'LIBRAS-BR',
          targetLanguage: 'pt-BR',
        }),
      }) as Response,
  );
  await TestBed.configureTestingModule({
    imports: [Via1PanelComponent],
    providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
  }).compileComponents();
  const fixture = TestBed.createComponent(Via1PanelComponent);
  fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
  fixture.componentRef.setInput('startInConversation', true);
  fixture.detectChanges();
  const panel = fixture.componentInstance;
  const tokens = [
    { conceptId: 'PRONOUN_I', gloss: 'EU', directionalVector: 'NONE', facialExpressionHint: null },
    {
      conceptId: 'VERB_WANT',
      gloss: 'QUERER',
      directionalVector: 'NONE',
      facialExpressionHint: 'NEUTRAL',
    },
    {
      conceptId: 'NOUN_WATER',
      gloss: 'AGUA',
      directionalVector: 'NONE',
      facialExpressionHint: null,
    },
  ];
  const push = (sequenceId: number, n: number, patch: Partial<UnifiedTranslationResult> = {}) => {
    fixture.componentRef.setInput('liveUpdate', {
      sessionId: 'cumulative',
      sequenceId,
      tokenCount: n,
      timestampMs: sequenceId * 100,
      conceptId: tokens[n - 1].conceptId,
      provisionalGloss: tokens
        .slice(0, n)
        .map((t) => t.gloss)
        .join(' '),
      sentenceTokens: tokens.slice(0, n),
      refinedSentence: n === 1 ? 'Eu.' : 'Eu quero água.',
      sourceLanguage: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
      directionalVector: 'NONE',
      confidence: 0.98,
      isFinal: true,
      ...patch,
    });
    fixture.detectChanges();
  };
  push(1, 1);
  push(3, 3);
  push(2, 2);
  expect(panel.collectedSegments()).toBe(1);
  expect(panel.canReviewWhole()).toBe(true);
  await panel.reviewWholeSentence();
  expect(JSON.parse(String(fetchMock.mock.calls[0][1]?.body)).tokens).toEqual(tokens);
  expect(panel.sentenceSuggestion()).toBe('Eu quero água.');
  push(4, 1, { isLowConfidence: true });
  expect(panel.sentenceSuggestion()).toBeNull();
  expect(panel.canReviewWhole()).toBe(false);
  push(5, 1);
  expect(panel.canReviewWhole()).toBe(false);
  panel.clearConversationDraft();
  push(8, 3, { sentenceTokens: tokens.slice(1) });
  expect(panel.canReviewWhole()).toBe(false);
  panel.clearConversationDraft();
  push(11, 3, { provisionalGloss: 'EU NAO QUERER AGUA' });
  expect(panel.canReviewWhole()).toBe(false);
  expect(fetchMock).toHaveBeenCalledTimes(1);
});
