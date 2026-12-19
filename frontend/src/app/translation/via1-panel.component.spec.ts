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
      'Aguardando sinal',
    );

    fixture.componentRef.setInput('cameraStatus', {
      state: 'UNRECOGNIZED_SIGN',
      message: 'Não reconheci este sinal',
      confidence: 0.28,
    });
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="via1-recognition-state"]')?.textContent?.trim()).toBe(
      'Aguardando sinal',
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
  it('withholds uncertain results and lets the user retry or correct without losing manual text', async () => {
    await TestBed.configureTestingModule({ imports: [Via1PanelComponent] }).compileComponents();
    const fixture = TestBed.createComponent(Via1PanelComponent);
    fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
    fixture.componentRef.setInput('isRealCapture', true);
    fixture.detectChanges();
    const result = {
      sessionId: 'test-camera',
      timestampMs: 100,
      conceptId: 'TEST',
      provisionalGloss: 'TESTE',
      refinedSentence: 'Sugestão possível.',
      sourceLanguage: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
      directionalVector: null,
      confidence: 0.95,
      isFinal: true,
    };
    fixture.componentRef.setInput('liveUpdate', result);
    fixture.detectChanges();
    expect(fixture.componentInstance.draftSentence()).toBe('Sugestão possível.');
    fixture.componentRef.setInput('liveUpdate', {
      ...result,
      confidence: 0.2,
      isLowConfidence: true,
      refinedSentence: 'Palpite incerto.',
    });
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).not.toContain('Palpite incerto.');
    expect(fixture.componentInstance.draftSentence()).toBe('');
    expect(el.textContent).toContain('Não consegui reconhecer');
    const button = (text: string) =>
      [...el.querySelectorAll('button')].find((b) => b.textContent?.trim() === text)!;
    button('Corrigir texto').click();
    const draft = el.querySelector<HTMLTextAreaElement>('[data-testid="via1-draft-input"]')!;
    expect(document.activeElement).toBe(draft);
    draft.value = 'Mensagem escrita.';
    draft.dispatchEvent(new Event('input'));
    fixture.detectChanges();
    button('Tentar de novo').click();
    fixture.detectChanges();
    expect(el.textContent).toContain('Câmera ativa. Sinalize novamente');
    expect(fixture.componentInstance.isRealCapture()).toBe(true);
    expect(draft.value).toBe('Mensagem escrita.');
  });
});
