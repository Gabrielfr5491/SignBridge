import { TestBed } from '@angular/core/testing';
import { SignHubService } from '../transport/sign-hub.service';
import { TextToSignResponse } from './text-to-sign.contracts';
import { SIGNBRIDGE_FETCH_FN } from './text-to-sign.service';
import { TranslatorPageComponent } from './translator-page.component';

describe('TranslatorPageComponent', () => {
  it('renders clear translator modes, main landmark, and collapsed diagnostics', async () => {
    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('main#main-content')).not.toBeNull();
    expect(compiled.querySelector('[role="status"][aria-live="polite"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="avatar-frames-count"]')?.textContent).toContain(
      '0',
    );
    expect(compiled.querySelector('[data-testid="via2-text-input"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="via2-translate-btn"]')).not.toBeNull();

    const diagnostics = compiled.querySelector(
      '[data-testid="diagnostics-drawer"]',
    ) as HTMLDetailsElement;
    expect(diagnostics.open).toBe(false);

    const signToTextTab = compiled.querySelector(
      '[data-testid="mode-sign-to-text"]',
    ) as HTMLButtonElement;
    signToTextTab.click();
    fixture.detectChanges();

    expect(compiled.querySelector('[data-testid="via1-target-lang"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="via1-demo-help-1s2s"]')).not.toBeNull();
  });

  it('updates avatar frame counter when pulsing left hand manually', async () => {
    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();

    const button = fixture.nativeElement.querySelector(
      '[data-testid="pulse-btn"]',
    ) as HTMLButtonElement;
    button.click();
    fixture.detectChanges();

    const countText = fixture.nativeElement.querySelector(
      '[data-testid="avatar-frames-count"]',
    )?.textContent;
    expect(countText?.trim()).toBe('1');
  });

  it('translates Via 2 phrase with localized URLs and without exposing raw PENDENTE_VALIDACAO code', async () => {
    const mockResponse: TextToSignResponse = {
      normalizedInput: 'quero água Gabriel',
      sourceLanguage: 'pt-BR',
      targetSignLocale: 'LIBRAS-BR',
      engine: 'RULE_BASED_FALLBACK',
      usedFallback: true,
      cacheHit: false,
      fallbackReason: null,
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
          clipUrl: '/api/clips/concepts/verb_want.glb?locale=LIBRAS-BR',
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
          clipUrl: '/api/clips/concepts/noun_water.glb?locale=LIBRAS-BR',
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
            '/api/clips/letters/g.glb?locale=LIBRAS-BR',
            '/api/clips/letters/a.glb?locale=LIBRAS-BR',
            '/api/clips/letters/b.glb?locale=LIBRAS-BR',
            '/api/clips/letters/r.glb?locale=LIBRAS-BR',
            '/api/clips/letters/i.glb?locale=LIBRAS-BR',
            '/api/clips/letters/e.glb?locale=LIBRAS-BR',
            '/api/clips/letters/l.glb?locale=LIBRAS-BR',
          ],
        },
      ],
    };

    const fetchMock = jest.fn(async () => {
      return {
        ok: true,
        status: 200,
        json: async () => mockResponse,
        text: async () => JSON.stringify(mockResponse),
      } as Response;
    });

    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();

    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();

    const input = fixture.nativeElement.querySelector(
      '[data-testid="via2-text-input"]',
    ) as HTMLInputElement;
    input.value = 'quero água Gabriel';
    input.dispatchEvent(new Event('input'));

    await fixture.componentInstance.translateAndPlayVia2();
    fixture.detectChanges();

    const glossText =
      fixture.nativeElement.querySelector('[data-testid="via2-gloss-list"]')?.textContent ?? '';
    expect(glossText).toContain('QUERER');
    expect(glossText).toContain('AGUA');
    expect(glossText).toContain('GABRIEL');
    expect(glossText).not.toContain('PENDENTE_VALIDACAO');
    expect(
      fixture.nativeElement.querySelector('[data-testid="via2-validation-note"]')?.textContent,
    ).toContain('revisão por especialistas');
    expect(fixture.componentInstance.via2TotalCount()).toBe(9);
  });

  it('streams captured frames fire-and-forget without calling echoFrame', async () => {
    const signHubMock = {
      connectionStatus: jest.fn(() => 'connected'),
      latestTranslation: jest.fn(() => null),
      connect: jest.fn(async () => undefined),
      disconnect: jest.fn(async () => undefined),
      echoFrame: jest.fn(),
      ping: jest.fn(async () => 12),
      sendHolisticFrame: jest.fn(),
    };

    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
      providers: [{ provide: SignHubService, useValue: signHubMock }],
    }).compileComponents();

    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();

    const internal = fixture.componentInstance as unknown as {
      handleCapturedFrame: (payload: unknown, capturedAtMs: number) => void;
    };

    internal.handleCapturedFrame(
      {
        sessionId: 'sess-local',
        timestampMs: 1000,
        sourceLanguage: 'LIBRAS-BR',
        isMirrored: true,
        poseWorldLandmarks: new Array(99).fill(0),
        leftHandWorldLandmarks: new Array(63).fill(0.1),
        rightHandWorldLandmarks: [],
        faceBlendshapes: new Array(52).fill(0),
      },
      performance.now() - 8,
    );

    expect(signHubMock.echoFrame).not.toHaveBeenCalled();
    expect(signHubMock.sendHolisticFrame).toHaveBeenCalledTimes(1);
    expect(fixture.componentInstance.framesReceivedByAvatar()).toBe(1);
    expect(fixture.componentInstance.hasLeftHand()).toBe(true);
  });
});
