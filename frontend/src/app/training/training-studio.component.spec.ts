import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import {
  HolisticCaptureService,
  HolisticCaptureStartOptions,
} from '../vision/holistic-capture.service';
import { TRAINING_TIMING_OPTIONS, TrainingStudioComponent } from './training-studio.component';

describe('TrainingStudioComponent', () => {
  let getContextSpy: jest.SpyInstance;

  beforeEach(() => {
    getContextSpy = jest
      .spyOn(HTMLCanvasElement.prototype, 'getContext')
      .mockImplementation(() => null);
    window.localStorage.removeItem('signbridge-tutor-progress-v1');
  });

  afterEach(() => {
    getContextSpy.mockRestore();
    window.localStorage.removeItem('signbridge-tutor-progress-v1');
  });

  it('requires a real capture, prepares it locally, and sends only on a separate action', async () => {
    let camera: HolisticCaptureStartOptions | undefined;
    const streaming = signal(false);
    const fakeCapture = {
      isStreaming: streaming,
      workerStatus: signal('Pronto'),
      start: async (options: HolisticCaptureStartOptions) => {
        camera = options;
        streaming.set(true);
        return true;
      },
      stop: () => streaming.set(false),
    };
    const json = (value: unknown, status = 200) =>
      ({ ok: status < 400, status, json: async () => value }) as Response;
    const fetchMock = jest.fn(async (url: RequestInfo | URL, init?: RequestInit) => {
      const target = String(url);
      if (target.endsWith('/api/training/catalog')) return json({ concepts: [], locales: [] });
      if (target.includes('/api/training/samples?')) return json([]);
      if (target.endsWith('/api/training/samples') && init?.method === 'POST') {
        return json(
          {
            sampleId: 'trn_test',
            participantId: 'signer-jest',
            conceptId: 'VERB_HELP',
            locale: 'LIBRAS-BR',
            frameCount: 2,
            durationSeconds: 3,
            clipUrl: '/api/training/clips/trn_test.glb',
            recordedAtUtc: new Date().toISOString(),
          },
          201,
        );
      }
      return json({}, 404);
    });
    await TestBed.configureTestingModule({
      imports: [TrainingStudioComponent],
      providers: [
        { provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock },
        { provide: HolisticCaptureService, useValue: { createSession: () => fakeCapture } },
        {
          provide: TRAINING_TIMING_OPTIONS,
          useValue: { countdownStepMs: 1, recordingDurationMs: 30 },
        },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(TrainingStudioComponent);
    try {
      fixture.detectChanges();
      await fixture.whenStable();
      const component = fixture.componentInstance;
      const root = fixture.nativeElement as HTMLElement;
      const sendRequests = () =>
        fetchMock.mock.calls.filter(
          ([url, init]) => String(url).endsWith('/api/training/samples') && init?.method === 'POST',
        );
      expect(component.activeTab()).toBe('tutor');
      expect(root.querySelectorAll('[data-testid="tutor-reviewed-lessons"] button')).toHaveLength(
        5,
      );
      await component.startRecording();
      expect(sendRequests()).toHaveLength(0);

      component.setTab('record');
      component.participantId.set('signer-jest');
      component.consentChecked.set(true);
      await component.onAcceptConsent();
      await component.startRecording();
      expect(component.pendingSample()).toBeNull(); // no synthetic fallback
      await component.toggleLiveCamera();
      await component.startRecording();
      expect(component.pendingSample()).toBeNull(); // camera, but no detected points
      fixture.detectChanges();

      const timer = window.setInterval(
        () =>
          camera?.onFrame(
            {
              sessionId: 'test-session',
              timestampMs: performance.now(),
              sourceLanguage: 'LIBRAS-BR',
              isMirrored: true,
              poseWorldLandmarks: [],
              leftHandWorldLandmarks: [],
              rightHandWorldLandmarks: [...component.referenceLandmarks()],
              faceBlendshapes: [],
            },
            performance.now(),
          ),
        2,
      );
      try {
        await component.startRecording();
      } finally {
        window.clearInterval(timer);
      }
      const captured = component.pendingSample();
      expect(captured?.frames.length).toBeGreaterThanOrEqual(2);
      expect(sendRequests()).toHaveLength(0);
      fixture.detectChanges();
      expect(root.querySelector('[data-testid="training-sample-review"]')).not.toBeNull();
      await component.sendSample();
      expect(sendRequests()).toHaveLength(1);
      expect(JSON.parse(String(sendRequests()[0][1]?.body))).toEqual(captured);
      expect(component.pendingSample()).toBeNull();

      component.setTab('tutor');
      await component.evaluateMatchedPose();
      fixture.detectChanges();
      expect(root.querySelector('[data-testid="tutor-overall-band"]')?.textContent?.trim()).toBe(
        'Green',
      );
      expect(
        fetchMock.mock.calls.some(([url]) => String(url).endsWith('/api/tutor/evaluate')),
      ).toBe(false);
    } finally {
      fixture.destroy();
    }
  }, 15_000);

  it('offers local simulation, accent-insensitive search, honest variant status and local progress', async () => {
    const fetchMock = jest.fn(async () => {
      throw new TypeError('Failed to fetch');
    });
    await TestBed.configureTestingModule({
      imports: [TrainingStudioComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();
    const fixture = TestBed.createComponent(TrainingStudioComponent);
    try {
      fixture.detectChanges();
      await fixture.whenStable();
      fixture.detectChanges();
      const root = fixture.nativeElement as HTMLElement;
      expect(fixture.componentInstance.referenceLandmarks()).toHaveLength(63);
      root.querySelector<HTMLButtonElement>('[data-testid="tutor-show-correction-btn"]')!.click();
      fixture.detectChanges();
      expect(root.querySelector('[data-testid="tutor-overall-band"]')?.textContent?.trim()).toBe(
        'Red',
      );
      expect(
        root.querySelector('[data-testid="tutor-primary-instruction"]')?.textContent,
      ).toContain('Indicador');
      expect(root.querySelector('[data-testid="tutor-simulated-tag"]')?.textContent).toContain(
        'Simulação local',
      );
      expect(root.textContent).toContain('Tentativa simulada');

      fixture.componentInstance.tutorSearch.set('agua');
      fixture.detectChanges();
      expect(fixture.componentInstance.filteredConcepts().map((item) => item.conceptId)).toEqual([
        'NOUN_WATER',
      ]);
      fixture.componentInstance.selectLesson('NOUN_WATER');
      fixture.componentInstance.rememberLesson();
      expect(window.localStorage.getItem('signbridge-tutor-progress-v1')).toContain('NOUN_WATER');
      fixture.componentInstance.clearProgress();
      expect(window.localStorage.getItem('signbridge-tutor-progress-v1')).toBeNull();
      const variant = root.querySelector<HTMLSelectElement>('#tutor-locale-select')!;
      variant.value = 'ASL-US';
      variant.dispatchEvent(new Event('change'));
      fixture.detectChanges();
      expect(root.querySelector('[data-testid="tutor-movement-guide"]')).toBeNull();
      expect(root.querySelector('[data-testid="tutor-unavailable"]')).not.toBeNull();
      expect(root.querySelector('[data-testid="training-error"]')).toBeNull();
    } finally {
      fixture.destroy();
    }
  });
  it('offers captioned study paths with explicit marking, resume and deletion without saving camera data', async () => {
    const fetchMock = jest.fn(async () => {
      throw new TypeError('Failed to fetch');
    });
    await TestBed.configureTestingModule({
      imports: [TrainingStudioComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();
    const key = 'signbridge-tutor-progress-v1';
    const first = TestBed.createComponent(TrainingStudioComponent);
    try {
      first.detectChanges();
      await first.whenStable();
      const component = first.componentInstance;
      const root = first.nativeElement as HTMLElement;
      expect(root.querySelectorAll('.sb-study-path-option')).toHaveLength(3);
      root.querySelector<HTMLButtonElement>('[data-testid="tutor-path-pedir-agua"]')!.click();
      first.detectChanges();
      expect(component.activeStudyStep()?.conceptId).toBe('VERB_WANT');
      expect(root.querySelector('.sb-study-phrase video')?.getAttribute('src')).toContain(
        'quero-agua-por-favor.webm',
      );
      expect(root.querySelector('.sb-study-phrase track')?.getAttribute('src')).toContain(
        'quero-agua-por-favor.vtt',
      );
      expect(root.textContent).toContain('Revisão linguística independente não confirmada');
      await component.evaluateMatchedPose();
      expect(component.activeStudyProgress()?.practiced).toEqual([]);
      component.markStudyStep();
      component.changeStudyStep(1);
      expect(component.activeStudyStep()?.conceptId).toBe('NOUN_WATER');
      expect(JSON.parse(window.localStorage.getItem(key)!).paths).toEqual([
        { pathId: 'pedir-agua', stepId: 'NOUN_WATER', practiced: ['VERB_WANT'] },
      ]);
    } finally {
      first.destroy();
    }
    const resumed = TestBed.createComponent(TrainingStudioComponent);
    try {
      resumed.detectChanges();
      await resumed.whenStable();
      const component = resumed.componentInstance;
      const root = resumed.nativeElement as HTMLElement;
      expect(component.resumeStudyPathId()).toBe('pedir-agua');
      component.startStudyPath('pedir-agua');
      expect(component.activeStudyStep()?.conceptId).toBe('NOUN_WATER');
      component.markStudyStep();
      resumed.detectChanges();
      expect(root.querySelector('[data-testid="tutor-path-complete"]')).not.toBeNull();
      expect(root.textContent).toContain('O que ainda rever');
      component.clearProgress();
      expect(component.activeStudyPathId()).toBeNull();
      expect(component.resumeStudyPathId()).toBeNull();
      expect(window.localStorage.getItem(key)).toBeNull();
    } finally {
      resumed.destroy();
    }
  });
});
