import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { UnifiedTranslationResult } from '../contracts/holistic.contracts';
import { Cloud } from '../account/cloud';
import { Teaching } from '../recording/teaching.service';
import { SignHubService } from '../transport/sign-hub.service';
import { SignRun } from '../transport/sign-reading';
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
  it('names both sides of the counter and offers service phrases to whoever is attending', async () => {
    await TestBed.configureTestingModule({ imports: [Via1PanelComponent] }).compileComponents();
    const fixture = TestBed.createComponent(Via1PanelComponent);
    fixture.componentRef.setInput('startInConversation', true);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const button = (text: string) =>
      [...el.querySelectorAll('button')].find((item) => item.textContent?.trim() === text)!;
    expect(el.textContent).toContain('Vez de quem usa Libras.');
    expect(button('Seu documento está pronto')).toBeUndefined();

    button('Passar a vez').click();
    fixture.detectChanges();
    expect(el.textContent).toContain('Vez de quem atende.');

    button('Seu documento está pronto').click();
    fixture.detectChanges();
    button('Confirmar mensagem').click();
    fixture.detectChanges();
    expect(el.querySelector('.sb-turn')?.textContent).toContain('Quem atende');
    expect(el.textContent).toContain('Vez de quem usa Libras.');
  });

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

it('keeps the last suggestion readable until the next sign starts', async () => {
  await TestBed.configureTestingModule({ imports: [Via1PanelComponent] }).compileComponents();
  const fixture = TestBed.createComponent(Via1PanelComponent);
  fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
  fixture.componentRef.setInput('startInConversation', true);
  fixture.componentRef.setInput('isRealCapture', true);
  fixture.componentRef.setInput('liveUpdate', {
    sessionId: 'local',
    sequenceId: 1,
    tokenCount: 1,
    timestampMs: 100,
    conceptId: 'PERSONAL_PHRASE',
    provisionalGloss: 'Quero água.',
    refinedSentence: 'Quero água.',
    sourceLanguage: 'LIBRAS-BR',
    targetLanguage: 'pt-BR',
    directionalVector: null,
    confidence: 0,
    isFinal: true,
    recognitionSource: 'personal-local',
  });
  fixture.detectChanges();
  const report = (state: string) => {
    fixture.componentRef.setInput('cameraStatus', { state, message: state, confidence: 0 });
    fixture.detectChanges();
  };

  report('AWAITING_SIGN');
  expect(fixture.nativeElement.textContent).toContain('Sugestão do treino pessoal');
  expect(fixture.componentInstance.refinedSentence()).toBe('Quero água.');

  report('DETECTING_SIGN');
  expect(fixture.componentInstance.previewOrigin()).toBeNull();
  expect(fixture.componentInstance.draftSentence()).toBe('Quero água.');
});

describe('signs read one by one', () => {
  const banco = { gloss: 'BANCO', text: 'Banco' };
  const pix = { gloss: 'PIX', text: 'Pix' };
  const doubt = (id: number) => ({ id, chosen: null, automatic: false, options: [banco, pix] });
  const name = (id: number) => ({
    ...doubt(id),
    spelled: 'ANA',
    options: [{ gloss: 'A-N-A', text: 'Ana', spelled: true }],
  });
  const seen = (run: SignRun, state = 'UNRECOGNIZED_SIGN') => ({
    state,
    message: 'Não reconheci este sinal',
    confidence: 0,
    run,
  });
  const sentence = (text: string, sequenceId: number) => ({
    sessionId: 'turn',
    sequenceId,
    tokenCount: 1,
    timestampMs: 100 * sequenceId,
    conceptId: 'libras-sentence',
    provisionalGloss: text.toUpperCase(),
    refinedSentence: text,
    sourceLanguage: 'LIBRAS-BR',
    targetLanguage: 'pt-BR',
    directionalVector: 'NONE',
    confidence: 0.95,
    isFinal: true,
  });

  async function open(conversation = true, cloud = { configured: false, record: jest.fn() }) {
    const hub = {
      chooseSign: jest.fn<Promise<SignRun | null>, unknown[]>(async () => null),
      chooseWord: jest.fn<Promise<SignRun | null>, unknown[]>(async () => null),
      removeSign: jest.fn<Promise<SignRun | null>, unknown[]>(async () => null),
      findSigns: jest.fn(async () => []),
      forgetSigns: jest.fn(async () => undefined),
    };
    await TestBed.configureTestingModule({
      imports: [Via1PanelComponent],
      providers: [
        { provide: SignHubService, useValue: hub },
        { provide: Cloud, useValue: cloud },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(Via1PanelComponent);
    fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
    fixture.componentRef.setInput('isRealCapture', true);
    fixture.componentRef.setInput('startInConversation', conversation);
    fixture.detectChanges();
    const element = fixture.nativeElement as HTMLElement;
    const set = (name: string, value: unknown) => {
      fixture.componentRef.setInput(name, value);
      fixture.detectChanges();
    };
    const group = () => element.querySelector('[data-testid="via1-sign-options"]');
    const press = async (text: string) => {
      const button = [...group()!.querySelectorAll('button')].find(
        (candidate) => candidate.textContent?.trim() === text,
      );
      button!.click();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { panel: fixture.componentInstance, hub, element, set, group, press };
  }

  it('asks about a sign without touching the message, and uses the sentence the server makes', async () => {
    const { panel, hub, set, group, press } = await open();
    set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2)] }));
    expect(group()?.textContent).toContain('Qual sinal você fez?');
    expect(panel.draftSentence()).toBe('');

    hub.chooseSign.mockResolvedValue({
      id: 1,
      text: 'Pix?',
      signs: [{ ...doubt(2), chosen: pix }],
    });
    await press('Pix');
    expect(hub.chooseSign).toHaveBeenCalledWith(2, 'PIX', 'pt-BR');
    expect(panel.draftSentence()).toBe('Pix?');
    expect(panel.confirmedMessages()).toHaveLength(0);
    expect(group()).toBeNull();
  });

  it('does not say that it failed after the person answers', async () => {
    const { element, set, press } = await open();
    const badge = element.querySelector('[data-testid="via1-recognition-state"]')!;
    const status = seen({ id: 1, text: '', signs: [doubt(2)] });
    set('cameraStatus', status);
    set('recognizerStatus', status);
    expect(badge.textContent).toContain('Qual sinal foi?');
    await press('Pix');
    expect(badge.textContent).toContain('Sinais lidos');
    expect(badge.classList).not.toContain('sb-stage-badge-warn');

    set('cameraStatus', { ...status, run: null });
    expect(badge.textContent).toContain('Não reconheci este sinal');
    expect(badge.classList).toContain('sb-stage-badge-warn');
  });

  it('keeps the question open while the person signs more', async () => {
    const { panel, set, group } = await open();
    set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2)] }));
    set('recognizerStatus', { state: 'DETECTING_SIGN', message: 'Lendo os sinais', confidence: 0 });
    set('liveUpdate', sentence('Quero pagar.', 1));
    expect(group()?.textContent).toContain('Pix');
    set('recognizerStatus', seen({ id: 3, text: '', signs: [doubt(4)] }));
    expect(panel.readSigns().map((sign) => sign.id)).toEqual([2, 4]);
    expect(panel.draftSentence()).toBe('Quero pagar.');
  });

  it('puts signs and sentences in the order they were made, whenever the answer comes', async () => {
    const { panel, set, press } = await open();
    set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2)] }));
    set('liveUpdate', sentence('Quero pagar.', 1));
    await press('Banco');
    expect(panel.draftSentence()).toBe('Banco Quero pagar.');
  });

  it('joins the words by itself when the server does not answer', async () => {
    const { panel, set, press } = await open();
    set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2), doubt(3)] }));
    await press('Pix');
    await press('Banco');
    expect(panel.draftSentence()).toBe('Pix banco');
  });

  it('puts a spelled word in the message as it is written', async () => {
    const { panel, hub, set, group, press } = await open();
    set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2), name(3)] }));
    await press('Banco');
    expect(group()?.textContent).toContain('Qual palavra você soletrou?');
    await press('Ana');
    expect(hub.chooseWord).toHaveBeenCalledWith(3, 'Ana', 'pt-BR');
    expect(hub.chooseSign).toHaveBeenCalledTimes(1);
    expect(panel.draftSentence()).toBe('Banco Ana');

    panel.useQuickMessage('Eu sou');
    set('recognizerStatus', seen({ id: 4, text: '', signs: [name(5)] }));
    await press('Ana');
    expect(panel.draftSentence()).toBe('Eu sou Ana');
  });

  it('never changes what the person is writing', async () => {
    const { panel, set, press } = await open();
    panel.useQuickMessage('Eu quero ir ao');
    const sure = { ...doubt(2), chosen: pix, automatic: true };
    set('recognizerStatus', seen({ id: 1, text: 'Pix', signs: [sure, doubt(3)] }));
    expect(panel.draftSentence()).toBe('Eu quero ir ao');
    expect(panel.pendingSegments().map((entry) => entry.text)).toEqual(['Pix']);
    await press('Banco');
    expect(panel.draftSentence()).toBe('Eu quero ir ao banco');
  });

  it('takes out what was not a sign', async () => {
    const { panel, hub, set, group, press } = await open();
    set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2)] }));
    await press('Não era um sinal');
    expect(hub.removeSign).toHaveBeenCalledWith(2, 'pt-BR');
    expect(group()).toBeNull();
    expect(panel.draftSentence()).toBe('');
  });

  it('starts clean after the message is confirmed, and forgets the person with the conversation', async () => {
    const { panel, hub, set, group, press } = await open();
    set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2), doubt(3)] }));
    await press('Pix');
    panel.confirmDraft(false);
    set('recognizerStatus', null);
    expect(group()).toBeNull();
    expect(panel.confirmedMessages()[0].text).toBe('Pix');
    expect(hub.forgetSigns).not.toHaveBeenCalled();
    panel.clearConversation();
    expect(hub.forgetSigns).toHaveBeenCalledTimes(1);
  });

  it('adds signs to a sentence outside the conversation mode too', async () => {
    const { panel, set, press } = await open(false);
    set('liveUpdate', sentence('Quero pagar.', 1));
    set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2)] }));
    await press('Pix');
    expect(panel.draftSentence()).toBe('Quero pagar. Pix');
    set('liveUpdate', sentence('Obrigado.', 2));
    expect(panel.draftSentence()).toBe('Quero pagar. Pix Obrigado.');
  });

  describe('while the site learns from the person', () => {
    const code = 'cafed000-0000-4000-8000-00000000000a';

    async function learn() {
      const opened = await open(true, { configured: true, record: jest.fn(async () => true) });
      const teaching = TestBed.inject(Teaching);
      const row = () => opened.element.querySelector<HTMLElement>('sb-teach-signs')!;
      return { ...opened, teaching, row };
    }

    it('offers it next to the signs, and never where recordings cannot be stored', async () => {
      const { set, row } = await learn();
      expect(row().hidden).toBe(true);
      set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2)] }));
      expect(row().hidden).toBe(false);
      expect(row().textContent).toContain('Ajudar o site a aprender');

      TestBed.resetTestingModule();
      const without = await open();
      without.set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2)] }));
      expect(without.element.querySelector('sb-teach-signs')).toBeNull();
    });

    it('teaches what the person answers, and nothing the camera decided alone', async () => {
      const { set, press, teaching } = await learn();
      const teach = jest.spyOn(teaching, 'teach');
      const unteach = jest.spyOn(teaching, 'unteach');
      const hold = jest.spyOn(teaching, 'hold');
      const sure = { ...doubt(2), chosen: pix, automatic: true };
      const signs = [sure, doubt(3), doubt(4)];
      set('recognizerStatus', seen({ id: 1, text: 'Pix', signs }));
      expect(hold).toHaveBeenCalledWith(signs);
      expect(teach).not.toHaveBeenCalled();
      await press('Banco');
      expect(teach.mock.calls).toEqual([[doubt(3), banco]]);
      await press('Não era um sinal');
      expect(unteach).toHaveBeenLastCalledWith(doubt(4));
    });

    it('does not teach a spelled word, which has no sign', async () => {
      const { set, press, teaching } = await learn();
      const teach = jest.spyOn(teaching, 'teach');
      const unteach = jest.spyOn(teaching, 'unteach');
      set('recognizerStatus', seen({ id: 1, text: '', signs: [name(2)] }));
      await press('Ana');
      expect(teach).not.toHaveBeenCalled();
      expect(unteach).toHaveBeenCalledWith(name(2));
    });

    it('tells whose turn it is and forgets the signs with the message', async () => {
      const { panel, set, press, teaching } = await learn();
      teaching.start(code);
      set('recognizerStatus', seen({ id: 1, text: '', signs: [doubt(2)] }));
      await press('Pix');
      const release = jest.spyOn(teaching, 'release');
      panel.confirmDraft(false);
      set('recognizerStatus', null);
      expect(release).toHaveBeenCalled();
      expect(panel.conversationTurn()).toBe(2);
      expect(teaching.learning()).toBe(false);
      panel.passTurn();
      set('recognizerStatus', null);
      expect(teaching.learning()).toBe(true);
    });

    it('turns off with the end of the conversation', async () => {
      const { panel, teaching } = await learn();
      teaching.start(code);
      panel.clearConversation();
      expect(teaching.code()).toBeNull();
    });
  });
});
