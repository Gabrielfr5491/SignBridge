import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { HubConnection, HubConnectionBuilder } from '@microsoft/signalr';
import { Cloud } from '../account/cloud';
import { handsUp } from '../recording/camera-frames.fixture';
import { Teaching } from '../recording/teaching.service';
import { SignHubService } from '../transport/sign-hub.service';
import { CameraRecognitionStatusUpdate } from '../transport/sign-reading';
import {
  HolisticCaptureSession,
  HolisticCaptureStartOptions,
} from '../vision/holistic-capture.service';
import { TextToSignResponse } from './text-to-sign.contracts';
import { SIGNBRIDGE_FETCH_FN } from './text-to-sign.service';
import { TranslatorPageComponent } from './translator-page.component';
import { StudioPersonalModel } from '../training/studio-personal-model';

describe('TranslatorPageComponent', () => {
  beforeEach(() => {
    jest.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => undefined);
  });

  afterEach(() => jest.restoreAllMocks());

  it('ignores an old response after switching direction and a newer request', async () => {
    let resolveA!: (response: Response) => void;
    let rejectC!: (reason: Error) => void;
    const response = (label: string) =>
      ({
        ok: true,
        json: async () => ({
          engine: label,
          targetSignLocale: 'LIBRAS-BR',
          items: [],
          coverageStatus: 'UNCOVERED',
        }),
      }) as Response;
    const fetchMock = jest
      .fn()
      .mockImplementationOnce(
        () =>
          new Promise<Response>((resolve) => {
            resolveA = resolve;
          }),
      )
      .mockResolvedValueOnce(response('Nova'))
      .mockImplementationOnce(
        () =>
          new Promise<Response>((_, reject) => {
            rejectC = reject;
          }),
      )
      .mockResolvedValueOnce(response('Mais recente'));
    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();
    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();
    const page = fixture.componentInstance;
    page.via2InputText.set('Frase A');
    const requestA = page.translateAndPlayVia2();
    page.setTranslatorMode('sign-to-text');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelector('.sb-stage-unit').hidden).toBe(true);
    expect(fetchMock.mock.calls[0][1].signal.aborted).toBe(true);
    page.setTranslatorMode('text-to-sign');
    expect(page.via2InputText()).toBe('Frase A');
    page.via2InputText.set('Frase B');
    await page.translateAndPlayVia2();
    resolveA(response('Antiga'));
    await requestA;
    expect(page.via2Engine()).toBe('Nova');
    expect(page.via2InputText()).toBe('Frase B');
    const requestC = page.translateAndPlayVia2();
    await page.translateAndPlayVia2();
    rejectC(new Error('Old request failed'));
    await requestC;
    expect(page.via2Engine()).toBe('Mais recente');
    expect(page.via2Error()).toBeNull();
  });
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
    ).toContain('em revisão');
    expect(fixture.componentInstance.via2TotalCount()).toBe(9);
  });

  it('streams captured frames fire-and-forget without calling echoFrame', async () => {
    const signHubMock = {
      connectionStatus: jest.fn(() => 'connected'),
      latestTranslation: jest.fn(() => null),
      latestCameraStatus: jest.fn(() => null),
      clearRecognitionStatus: jest.fn(),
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

  it('uses the validated studio model locally for two turns without sending any camera points', async () => {
    const hub = {
      connectionStatus: jest.fn(() => 'disconnected'),
      latestTranslation: jest.fn(() => null),
      latestCameraStatus: jest.fn(() => null),
      clearRecognitionStatus: jest.fn(),
      connect: jest.fn(async () => undefined),
      disconnect: jest.fn(async () => undefined),
      sendHolisticFrame: jest.fn(),
      ping: jest.fn(async () => 12),
    };
    const personal = {
      ready: () => true,
      recognize: jest.fn().mockReturnValueOnce('Olá.').mockReturnValueOnce('Quero água.'),
    };
    let capture!: HolisticCaptureStartOptions;
    jest.spyOn(HolisticCaptureSession.prototype, 'start').mockImplementation(async function (
      this: HolisticCaptureSession,
      options,
    ) {
      capture = options;
      this.isStreaming.set(true);
      return true;
    });
    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
      providers: [
        { provide: SignHubService, useValue: hub },
        { provide: StudioPersonalModel, useValue: personal },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();
    const page = fixture.componentInstance;
    page.setTranslatorMode('sign-to-text');
    const teaching = TestBed.inject(Teaching);
    const taught = jest.spyOn(teaching, 'see');
    teaching.start('cafed000-0000-4000-8000-00000000000a');
    page.selectPersonalMode(true);
    expect(teaching.code()).toBeNull();
    fixture.detectChanges();
    await page.startPipeline();
    fixture.detectChanges();
    expect(hub.connect).not.toHaveBeenCalled();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="translator-personal-active"]')?.textContent).toContain(
      'Treino pessoal ativo',
    );
    let time = 0;
    const feed = (rest: boolean, i = 0) => {
      time += 100;
      const pose = Array<number>(99).fill(0);
      pose[33] = -0.2;
      pose[36] = 0.2;
      pose[70] = 0.6;
      pose[73] = 0.6;
      pose[46] = rest ? 0.7 : 0.1;
      pose[49] = rest ? 0.7 : 0.1;
      pose[48] = 0.2 + i * 0.02;
      const hand = Array<number>(63).fill(0);
      for (let j = 0; j < 21; j++) hand[j * 3 + 1] = j * 0.005;
      capture.onFrame(
        {
          sessionId: capture.sessionId,
          timestampMs: time,
          sourceLanguage: 'LIBRAS-BR',
          isMirrored: true,
          poseWorldLandmarks: pose,
          leftHandWorldLandmarks: [],
          rightHandWorldLandmarks: hand,
          faceBlendshapes: Array<number>(52).fill(0),
        },
        time,
      );
      fixture.detectChanges();
    };
    const turn = () => {
      for (let i = 0; i < 7; i++) feed(true);
      for (let i = 0; i < 10; i++) feed(false, i);
      for (let i = 0; i < 11; i++) feed(true);
    };
    turn();
    expect(el.querySelector<HTMLTextAreaElement>('[data-testid="via1-draft-input"]')?.value).toBe(
      'Olá.',
    );
    expect(el.textContent).toContain('Sugestão do treino pessoal');
    turn();
    expect(el.querySelector<HTMLTextAreaElement>('[data-testid="via1-draft-input"]')?.value).toBe(
      'Olá. Quero água.',
    );
    expect(personal.recognize).toHaveBeenCalledTimes(2);
    expect(hub.sendHolisticFrame).not.toHaveBeenCalled();
    expect(taught).not.toHaveBeenCalled();
    expect(el.querySelector('[data-testid="via1-confirmed-list"]')?.textContent).toContain(
      'Nenhuma mensagem confirmada',
    );
    page.stopPipeline();
  });

  it('sends the movement of a sign the person chose only after they authorise it, and pauses with the camera', async () => {
    const pix = { gloss: 'PIX', text: 'Pix' };
    const status = signal<CameraRecognitionStatusUpdate | null>(null);
    const hub = {
      connectionStatus: jest.fn(() => 'connected'),
      latestTranslation: jest.fn(() => null),
      latestCameraStatus: status,
      clearRecognitionStatus: jest.fn(() => status.set(null)),
      connect: jest.fn(async () => undefined),
      disconnect: jest.fn(async () => undefined),
      sendHolisticFrame: jest.fn(),
      ping: jest.fn(async () => 12),
      chooseSign: jest.fn(async () => null),
    };
    const record = jest.fn<Promise<boolean>, unknown[]>(async () => true);
    let capture!: HolisticCaptureStartOptions;
    jest.spyOn(HolisticCaptureSession.prototype, 'start').mockImplementation(async function (
      this: HolisticCaptureSession,
      options,
    ) {
      capture = options;
      this.isStreaming.set(true);
      return true;
    });
    jest.spyOn(HolisticCaptureSession.prototype, 'stop').mockImplementation(function (
      this: HolisticCaptureSession,
    ) {
      this.isStreaming.set(false);
    });
    Object.assign(crypto, { randomUUID: () => 'take' });
    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
      providers: [
        { provide: SignHubService, useValue: hub },
        { provide: Cloud, useValue: { configured: true, record } },
      ],
    }).compileComponents();
    const teaching = TestBed.inject(Teaching);
    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();
    const page = fixture.componentInstance;
    page.setTranslatorMode('sign-to-text');
    fixture.detectChanges();
    await page.startPipeline();
    let time = 0;
    const signNow = () => {
      for (const end = time + 3000; time < end; time += 50)
        capture.onFrame({ ...handsUp, timestampMs: time }, performance.now());
      const sign = { id: time, chosen: null, automatic: false, options: [pix] };
      status.set({
        state: 'UNRECOGNIZED_SIGN',
        message: 'Qual sinal foi?',
        confidence: 0,
        run: { id: time, text: '', signs: [{ ...sign, from: time - 2000, to: time - 1000 }] },
      });
      fixture.detectChanges();
      const options = fixture.nativeElement.querySelector('[data-testid="via1-sign-options"]');
      (options as HTMLElement).querySelector('button')!.click();
    };
    signNow();
    expect(record).not.toHaveBeenCalled();

    teaching.start('cafed000-0000-4000-8000-00000000000a');
    signNow();
    expect(record.mock.calls.map(([op, , arg]) => [op, (arg as { sign: string }).sign])).toEqual([
      ['save', 'PIX'],
    ]);
    page.stopPipeline();
    expect(teaching.paused()).toBe(true);
    fixture.destroy();
    expect(teaching.code()).toBeNull();
  });

  it('clears framing feedback on either hand, including late hub events and a camera restart', async () => {
    const connection = () => ({
      on: jest.fn(),
      onclose: jest.fn(),
      onreconnecting: jest.fn(),
      onreconnected: jest.fn(),
      start: jest.fn().mockResolvedValue(undefined),
      stop: jest.fn().mockResolvedValue(undefined),
    });
    const first = connection();
    const second = connection();
    jest
      .spyOn(HubConnectionBuilder.prototype, 'build')
      .mockReturnValueOnce(first as unknown as HubConnection)
      .mockReturnValueOnce(second as unknown as HubConnection);
    let capture!: HolisticCaptureStartOptions;
    jest.spyOn(HolisticCaptureSession.prototype, 'start').mockImplementation(async function (
      this: HolisticCaptureSession,
      options,
    ) {
      capture = options;
      this.isStreaming.set(true);
      return true;
    });
    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
    }).compileComponents();
    const fixture = TestBed.createComponent(TranslatorPageComponent);
    const el = fixture.nativeElement as HTMLElement;
    const click = (id: string) => {
      el.querySelector<HTMLButtonElement>(`[data-testid="${id}"]`)!.click();
      fixture.detectChanges();
    };
    const start = jest.spyOn(fixture.componentInstance, 'startPipeline');
    const startCamera = async () => {
      click('start-btn');
      await start.mock.results[start.mock.results.length - 1].value;
      fixture.detectChanges();
    };
    const frame = (hand?: 'left' | 'right') => {
      const points = Array<number>(63).fill(0.1);
      capture.onFrame(
        {
          sessionId: capture.sessionId,
          timestampMs: performance.now(),
          sourceLanguage: 'LIBRAS-BR',
          isMirrored: false,
          poseWorldLandmarks: [],
          faceBlendshapes: [],
          leftHandWorldLandmarks: hand === 'left' ? points : [],
          rightHandWorldLandmarks: hand === 'right' ? points : [],
        },
        performance.now(),
      );
      fixture.detectChanges();
    };
    const hubEvent = (
      hub: typeof first,
      state: CameraRecognitionStatusUpdate['state'],
      run?: CameraRecognitionStatusUpdate['run'],
    ) => {
      const handler = hub.on.mock.calls.find(([name]) => name === 'CameraStatusUpdate')![1];
      handler({ state, message: state, confidence: 0, run });
      fixture.detectChanges();
    };
    const instruction = () => el.querySelector('.sb-camera-instruction')?.textContent;
    fixture.detectChanges();
    click('mode-sign-to-text');
    await startCamera();
    for (const hand of ['right', 'left'] as const) {
      frame();
      frame();
      expect(instruction()).not.toContain('Mãos fora do quadro');
      frame();
      hubEvent(first, 'HANDS_OUT_OF_FRAME');
      expect(instruction()).toContain('Mãos fora do quadro');
      frame(hand);
      expect(instruction()).toContain('Câmera ativa');
      hubEvent(first, 'HANDS_OUT_OF_FRAME');
      expect(instruction()).toContain('Câmera ativa');
    }
    // The person lowers the hands to look at the options, and raises one to touch the right one.
    for (let i = 0; i < 3; i++) frame();
    hubEvent(first, 'UNRECOGNIZED_SIGN', {
      id: 1,
      text: '',
      signs: [
        { id: 2, chosen: null, automatic: false, options: [{ gloss: 'BANCO', text: 'Banco' }] },
      ],
    });
    expect(instruction()).toContain('Pode continuar sinalizando');
    const options = () => el.querySelector('[data-testid="via1-sign-options"]')?.textContent;
    expect(options()).toContain('Banco');
    frame('right');
    hubEvent(first, 'DETECTING_SIGN');
    expect(options()).toContain('Banco');
    hubEvent(first, 'UNRECOGNIZED_SIGN');
    hubEvent(first, 'HANDS_OUT_OF_FRAME');
    expect(instruction()).toContain('Não reconhecemos esse sinal');
    first.onreconnecting.mock.calls[0][0]();
    first.onreconnected.mock.calls[0][0]();
    fixture.detectChanges();
    expect(instruction()).toContain('Câmera ativa');
    frame();
    frame();
    click('stop-btn');
    await startCamera();
    frame();
    hubEvent(first, 'UNRECOGNIZED_SIGN');
    expect(instruction()).toContain('Câmera ativa');
    hubEvent(second, 'PARTIAL_RESULT');
    expect(el.querySelector('[data-testid="via1-recognition-state"]')?.textContent).toContain(
      'Resultado parcial',
    );
    expect(el.querySelector<HTMLTextAreaElement>('[data-testid="via1-draft-input"]')?.value).toBe(
      '',
    );
    click('stop-btn');
  });

  it('handles 2D Libras video fallback, uncovered phrases, and ambiguity prompts', async () => {
    const fetchMock = jest.fn(async (_input: RequestInfo | URL, init?: RequestInit) => {
      const body = JSON.parse(String(init?.body ?? '{}')) as { text?: string };
      const text = (body.text ?? '').toLowerCase();
      if (text.includes('banco')) {
        const ambigPayload: TextToSignResponse = {
          normalizedInput: 'Vou ao banco',
          sourceLanguage: 'pt-BR',
          targetSignLocale: 'LIBRAS-BR',
          engine: 'RULE_BASED_FALLBACK',
          usedFallback: true,
          cacheHit: false,
          fallbackReason: null,
          crossFadeSeconds: 0.22,
          items: [],
          coverageStatus: 'AMBIGUOUS',
          ambiguityPrompt: {
            term: 'BANCO',
            question: 'Banco financeiro ou banco para sentar?',
            options: [
              {
                id: 'BANK_FINANCE',
                label: 'Banco financeiro (agência / caixa)',
                targetConceptOrSense: 'BANK_FINANCE',
                isCoveredInLibras: false,
              },
              {
                id: 'BANK_SEAT',
                label: 'Banco para sentar (assento no campus)',
                targetConceptOrSense: 'BANK_SEAT',
                isCoveredInLibras: false,
              },
            ],
          },
        };
        return {
          ok: true,
          status: 200,
          json: async () => ambigPayload,
          text: async () => JSON.stringify(ambigPayload),
        } as Response;
      }

      const uncoveredPayload: TextToSignResponse = {
        normalizedInput: body.text ?? '',
        sourceLanguage: 'pt-BR',
        targetSignLocale: 'LIBRAS-BR',
        engine: 'RULE_BASED_FALLBACK',
        usedFallback: true,
        cacheHit: false,
        fallbackReason: null,
        crossFadeSeconds: 0.22,
        items: [],
        coverageStatus: 'UNCOVERED',
        untranslatedSpans: [body.text ?? ''],
        reviewedVideoUrl: null,
        reviewedCaptionVttUrl: null,
      };
      return {
        ok: true,
        status: 200,
        json: async () => uncoveredPayload,
        text: async () => JSON.stringify(uncoveredPayload),
      } as Response;
    });

    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();

    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();

    (
      fixture.nativeElement.querySelector(
        '[data-testid="stage-video-mode-toggle"]',
      ) as HTMLButtonElement
    ).click();
    fixture.detectChanges();

    const input = fixture.nativeElement.querySelector(
      '[data-testid="via2-text-input"]',
    ) as HTMLInputElement;
    input.value = 'Vou ao banco';
    input.dispatchEvent(new Event('input'));
    await fixture.componentInstance.translateAndPlayVia2();
    fixture.detectChanges();

    expect(
      fixture.nativeElement.querySelector('[data-testid="via2-ambiguity-box"]')?.textContent,
    ).toContain('Banco financeiro ou banco para sentar?');

    input.value = 'frase inventada fora do catalogo';
    input.dispatchEvent(new Event('input'));
    await fixture.componentInstance.translateAndPlayVia2();
    fixture.detectChanges();

    expect(
      fixture.nativeElement.querySelector('[data-testid="libras-uncovered-notice"]')?.textContent,
    ).toContain('Ainda não temos esta frase em Libras');
  });

  it('opens local Libras demo without calling API and preserves free text with single offline warning', async () => {
    const fetchMock = jest.fn(async () => {
      throw new TypeError('Failed to fetch');
    });

    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();

    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(
      el.querySelector('[data-testid="webgl-diagnostic-status"]')?.textContent?.trim(),
    ).toBeTruthy();

    // 1. Click "Experimentar uma frase" -> plays bundled clip locally without hitting fetch
    (el.querySelector('[data-testid="via2-demo-btn"]') as HTMLButtonElement).click();
    fixture.detectChanges();

    expect(fetchMock).not.toHaveBeenCalled();
    expect(el.querySelector('[data-testid="stage-demo-badge"]')?.textContent).toContain(
      'Demonstração em Libras',
    );
    const video = el.querySelector('[data-testid="libras-fallback-video"]') as HTMLVideoElement;
    expect(video).not.toBeNull();
    expect(video.getAttribute('src')).toContain('ola-onde-fica-o-banheiro.webm');
    expect(el.querySelector('[data-testid="via2-error"]')).toBeNull();

    // 2. Submit custom free text when API is offline -> keeps input and shows single clean warning
    const input = el.querySelector('[data-testid="via2-text-input"]') as HTMLInputElement;
    input.value = 'Preciso falar com a secretaria amanhã';
    input.dispatchEvent(new Event('input'));
    await fixture.componentInstance.translateAndPlayVia2();
    fixture.detectChanges();

    expect(input.value).toBe('Preciso falar com a secretaria amanhã');
    expect(el.querySelector('[data-testid="via2-error"]')?.textContent?.trim()).toBe(
      'Tradução ao vivo indisponível. Você ainda pode ver os exemplos.',
    );
    expect(el.querySelector('.sb-caption-text')?.textContent).not.toContain('Failed to fetch');
  });
});

describe('conversation avatar reply', () => {
  beforeEach(() =>
    jest.spyOn(HTMLMediaElement.prototype, 'pause').mockImplementation(() => undefined),
  );
  afterEach(() => jest.restoreAllMocks());
  it('uses the real text-to-sign endpoint, rejects incomplete replies and retains the original text', async () => {
    const fetchMock = jest.fn().mockResolvedValue({
      ok: true,
      json: async () => ({
        coverageStatus: 'PARTIAL',
        targetSignLocale: 'LIBRAS-BR',
        untranslatedSpans: ['onde'],
        items: [
          {
            conceptId: 'NOUN_BATHROOM',
            gloss: 'BANHEIRO',
            clipUrl: '/api/clips/concepts/noun_bathroom.glb',
            letterClipUrls: [],
            isFingerspelling: false,
          },
        ],
      }),
    });
    await TestBed.configureTestingModule({
      imports: [TranslatorPageComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();
    const fixture = TestBed.createComponent(TranslatorPageComponent);
    fixture.detectChanges();
    const page = fixture.componentInstance;
    page.setTranslatorMode('sign-to-text');
    await page.prepareConversationReply('Onde fica o banheiro?');
    fixture.detectChanges();
    expect(page.conversationReplyStatus()).toBe('unavailable');
    expect(page.conversationReplyNotice()).toContain('O avatar não tem sinal para “onde”.');
    expect(page.conversationReplyText()).toBe('Onde fica o banheiro?');
    expect(
      fixture.nativeElement.querySelector('[data-testid="conversation-reply-text"]').textContent,
    ).toContain('Onde fica o banheiro?');
    expect(fetchMock.mock.calls[0][0]).toContain('/api/translate/text-to-sign');
    expect(JSON.parse(fetchMock.mock.calls[0][1].body).text).toBe('Onde fica o banheiro?');
    expect(fixture.nativeElement.querySelector('sb-avatar-viewer').hidden).toBe(true);
    page.closeConversationReply();
    fixture.detectChanges();
    expect(page.translatorMode()).toBe('sign-to-text');
    expect(page.conversationReplyText()).toBeNull();
  });
});
