import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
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

  it('trains only this browser: real captures, no code or upload, and a link to the recording page', async () => {
    window.localStorage.removeItem('signbridge.studio-personal-v1');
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
    const fetchMock = jest.fn<Promise<Response>, [RequestInfo | URL, RequestInit?]>(
      async () =>
        ({ ok: true, status: 200, json: async () => ({ concepts: [], locales: [] }) }) as Response,
    );
    await TestBed.configureTestingModule({
      imports: [TrainingStudioComponent],
      providers: [
        provideRouter([]),
        { provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock },
        { provide: HolisticCaptureService, useValue: { createSession: () => fakeCapture } },
        {
          provide: TRAINING_TIMING_OPTIONS,
          useValue: { countdownStepMs: 1, recordingDurationMs: 60 },
        },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(TrainingStudioComponent);
    try {
      fixture.detectChanges();
      await fixture.whenStable();
      const component = fixture.componentInstance;
      const root = fixture.nativeElement as HTMLElement;
      const byId = (id: string) => root.querySelector<HTMLElement>(`[data-testid="${id}"]`);
      expect(component.activeTab()).toBe('tutor');
      expect(root.querySelectorAll('[data-testid="tutor-reviewed-lessons"] button')).toHaveLength(
        5,
      );
      expect(byId('studio-tab-record')?.textContent?.trim()).toBe('Treinar meu reconhecedor');

      component.setTab('record');
      fixture.detectChanges();
      expect(byId('training-record-elsewhere')?.querySelector('a')?.getAttribute('href')).toBe(
        '/gravar',
      );
      expect(byId('training-participant-id')).toBeNull();
      expect(byId('training-send-sample')).toBeNull();

      await component.startRecording();
      expect(component.pendingSample()).toBeNull(); // no camera, no synthetic fallback
      await component.toggleLiveCamera();
      await component.startRecording();
      expect(component.pendingSample()).toBeNull(); // camera, but no detected points

      let step = 0;
      const timer = window.setInterval(() => {
        step++;
        const pose = Array<number>(99).fill(0);
        pose[33] = -0.2;
        pose[36] = 0.2;
        pose[70] = 0.6;
        pose[73] = 0.6;
        pose[46] = 0.1;
        pose[49] = 0.1;
        pose[48] = 0.2 + step * 0.012;
        const hand = Array<number>(63).fill(0);
        for (let j = 0; j < 21; j++) hand[j * 3 + 1] = j * 0.005;
        camera?.onFrame(
          {
            sessionId: 'test-session',
            timestampMs: step * 33,
            sourceLanguage: 'LIBRAS-BR',
            isMirrored: true,
            poseWorldLandmarks: pose,
            leftHandWorldLandmarks: [],
            rightHandWorldLandmarks: hand,
            faceBlendshapes: Array<number>(52).fill(0),
          },
          performance.now(),
        );
      }, 2);
      try {
        component.setPersonalPhraseMode(true);
        await component.startRecording();
        expect(component.studioError()).toContain('frase em português');
        component.personalPhrase.set('Quero água.');
        await component.startRecording();
      } finally {
        window.clearInterval(timer);
      }
      expect(component.pendingSample()?.label).toBe('Quero água.');
      fixture.detectChanges();
      expect(byId('training-sample-review')).not.toBeNull();
      byId('training-use-personal')!.click();
      fixture.detectChanges();
      expect(component.personalModel.labels()).toEqual([
        { label: 'Quero água.', examples: 1, validated: false },
      ]);
      // A take is used once: the next example, or the check, needs a new one.
      expect(component.pendingSample()).toBeNull();
      expect(byId('training-sample-review')).toBeNull();

      component.setTab('tutor');
      await component.evaluateMatchedPose();
      fixture.detectChanges();
      expect(byId('tutor-overall-band')?.textContent?.trim()).toBe('Green');
      expect(fetchMock.mock.calls.map(([url]) => new URL(String(url)).pathname)).toEqual([
        '/api/training/catalog',
      ]);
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
      providers: [provideRouter([]), { provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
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
      providers: [provideRouter([]), { provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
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
      expect(root.querySelector('.sb-study-phrase video')).toBeNull();
      expect(root.querySelector('.sb-study-phrase')?.textContent).toContain(
        'Quero água, por favor',
      );
      expect(
        root.querySelector('[data-testid="tutor-reference-diagram"] svg circle'),
      ).not.toBeNull();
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
