import { TestBed } from '@angular/core/testing';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import {
  TrainingCatalogResponse,
  TrainingSampleResponse,
  TutorEvaluateResponse,
  TutorReferenceResponse,
} from './training.contracts';
import { TRAINING_TIMING_OPTIONS, TrainingStudioComponent } from './training-studio.component';

describe('TrainingStudioComponent', () => {
  let getContextSpy: jest.SpyInstance;

  beforeEach(() => {
    getContextSpy = jest
      .spyOn(HTMLCanvasElement.prototype, 'getContext')
      .mockImplementation(() => null);
  });

  afterEach(() => {
    getContextSpy.mockRestore();
  });

  it('enforces LGPD consent, records dual-purpose clip, and evaluates Green/Red tutor bands', async () => {
    const mockCatalog: TrainingCatalogResponse = {
      concepts: [
        {
          conceptId: 'VERB_HELP',
          category: 'DirectionalVerb',
          librasGloss: 'AJUDAR',
          aslGloss: 'HELP',
        },
      ],
      locales: ['LIBRAS-BR', 'LIBRAS-BA', 'LIBRAS-SP', 'ASL-US'],
    };

    const refLandmarks = new Array<number>(63)
      .fill(0)
      .map((_, i) => (i % 3 === 1 ? -0.05 * Math.floor(i / 3) : 0.01));
    const mockRef: TutorReferenceResponse = {
      conceptId: 'VERB_HELP',
      leftHanded: false,
      handWorldLandmarks: refLandmarks,
    };

    const mockUpload: TrainingSampleResponse = {
      sampleId: 'trn_mock_01',
      participantId: 'signer-jest',
      conceptId: 'VERB_HELP',
      locale: 'LIBRAS-BA',
      frameCount: 90,
      durationSeconds: 3.0,
      glbValid: true,
      landmarksOnly: true,
      clipUrl: '/api/training/clips/trn_mock_01.glb',
      datasetFilePath: '/tmp/trn_mock_01.json',
      recordedAtUtc: new Date().toISOString(),
    };

    const fetchMock = jest.fn(async (url: RequestInfo | URL, init?: RequestInit) => {
      const target = String(url);
      if (target.endsWith('/api/training/catalog')) {
        return { ok: true, status: 200, json: async () => mockCatalog } as Response;
      }
      if (target.includes('/api/tutor/reference/')) {
        return { ok: true, status: 200, json: async () => mockRef } as Response;
      }
      if (target.includes('/api/training/samples?')) {
        return { ok: true, status: 200, json: async () => [] } as Response;
      }
      if (target.endsWith('/api/training/samples') && init?.method === 'POST') {
        return { ok: true, status: 201, json: async () => mockUpload } as Response;
      }
      if (target.endsWith('/api/tutor/evaluate') && init?.method === 'POST') {
        const evalPayload: TutorEvaluateResponse = {
          conceptId: 'VERB_HELP',
          mirrorTargetForLeftHanded: false,
          overallBand: 'Green',
          overallColorHex: '#10B981',
          averageErrorDegrees: 0,
          maxErrorDegrees: 0,
          worstJointName: 'RightHandThumb1',
          serverEvaluationMs: 0.4,
          joints: [],
          redHints: [],
        };
        return { ok: true, status: 200, json: async () => evalPayload } as Response;
      }
      return { ok: false, status: 404, text: async () => 'Not found' } as Response;
    });

    await TestBed.configureTestingModule({
      imports: [TrainingStudioComponent],
      providers: [
        { provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock },
        {
          provide: TRAINING_TIMING_OPTIONS,
          useValue: { countdownStepMs: 1, recordingDurationMs: 5 },
        },
      ],
    }).compileComponents();

    const fixture = TestBed.createComponent(TrainingStudioComponent);
    try {
      fixture.detectChanges();
      await fixture.whenStable();
      fixture.detectChanges();

      const el = fixture.nativeElement as HTMLElement;
      expect(el.querySelector('[data-testid="tutor-human-status"]')?.textContent?.trim()).toBe(
        'Ainda não avaliado',
      );
      expect(el.querySelectorAll('[data-testid="tutor-reviewed-lessons"] button').length).toBe(5);

      const recordBtn = el.querySelector(
        '[data-testid="training-record-btn"]',
      ) as HTMLButtonElement;
      expect(recordBtn.disabled).toBe(true);
      expect(el.querySelector('[data-testid="training-lock-reason"]')?.textContent).toContain(
        'Confirmar consentimento',
      );

      const testModeDrawer = el.querySelector(
        '[data-testid="tutor-test-mode"]',
      ) as HTMLDetailsElement;
      expect(testModeDrawer.open).toBe(false);

      const checkbox = el.querySelector(
        '[data-testid="training-consent-checkbox"]',
      ) as HTMLInputElement;
      checkbox.checked = true;
      checkbox.dispatchEvent(new Event('change'));
      await fixture.componentInstance.onAcceptConsent();
      fixture.detectChanges();

      expect(recordBtn.disabled).toBe(false);

      await fixture.componentInstance.startRecording();
      fixture.detectChanges();

      expect(el.querySelector('[data-testid="training-samples-list"]')?.textContent).toContain(
        'VERB_HELP',
      );

      await fixture.componentInstance.evaluateMatchedPose();
      fixture.detectChanges();

      expect(el.querySelector('[data-testid="tutor-overall-band"]')?.textContent?.trim()).toBe(
        'Green',
      );
    } finally {
      fixture.destroy();
    }
  }, 15_000);

  it('loads local reference immediately and runs simulated correction offline without API errors', async () => {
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

      const el = fixture.nativeElement as HTMLElement;
      expect(fixture.componentInstance.referenceLandmarks().length).toBe(63);
      expect(el.querySelector('[data-testid="training-error"]')).toBeNull();

      const showCorrectionBtn = el.querySelector(
        '[data-testid="tutor-show-correction-btn"]',
      ) as HTMLButtonElement;
      expect(showCorrectionBtn).not.toBeNull();

      showCorrectionBtn.click();
      await fixture.whenStable();
      fixture.detectChanges();

      expect(fixture.componentInstance.studentLandmarks().length).toBe(63);
      expect(el.querySelector('[data-testid="tutor-overall-band"]')?.textContent?.trim()).toBe(
        'Red',
      );
      expect(el.querySelector('[data-testid="tutor-primary-instruction"]')?.textContent).toContain(
        'Indicador',
      );
      expect(el.querySelector('[data-testid="tutor-simulated-tag"]')?.textContent).toContain(
        'Simulação local',
      );
      expect(el.querySelector('[data-testid="training-error"]')).toBeNull();
    } finally {
      fixture.destroy();
    }
  });
});
