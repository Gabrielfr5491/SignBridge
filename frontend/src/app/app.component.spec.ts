import { TestBed } from '@angular/core/testing';
import { AppComponent } from './app.component';
import { TextToSignResponse } from './translation/text-to-sign.contracts';
import { SIGNBRIDGE_FETCH_FN } from './translation/text-to-sign.service';

describe('AppComponent', () => {
  it('renders clear translator modes, explicit camera/avatar status and collapsed diagnostics', async () => {
    await TestBed.configureTestingModule({
      imports: [AppComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(fixture.componentInstance.title()).toBe('SignBridge 3D');
    expect(compiled.querySelector('h1')?.textContent).toContain('SignBridge 3D');
    expect(compiled.querySelector('.sb-subtitle')?.textContent?.trim()).toBe(
      'Tradução entre texto, voz e línguas de sinais',
    );
    expect(compiled.querySelector('main#main-content')).not.toBeNull();
    expect(compiled.querySelector('[role="status"][aria-live="polite"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="connection-status"]')?.textContent).toContain(
      'Câmera: Desconectado',
    );
    expect(compiled.querySelector('[data-testid="avatar-status-pill"]')?.textContent).toContain(
      'Avatar:',
    );
    expect(compiled.querySelector('[data-testid="avatar-frames-count"]')?.textContent).toContain(
      '0',
    );
    expect(compiled.querySelector('[data-testid="via2-text-input"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="via2-translate-btn"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="nav-training-link"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="nav-room-link"]')).not.toBeNull();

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
      imports: [AppComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(AppComponent);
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

  it('translates Via 2 phrase without exposing raw PENDENTE_VALIDACAO code', async () => {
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
      imports: [AppComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();

    const fixture = TestBed.createComponent(AppComponent);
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
    expect(
      fixture.nativeElement.querySelector('[data-testid="via2-total-count"]')?.textContent?.trim(),
    ).toBe('9');
  });
});
