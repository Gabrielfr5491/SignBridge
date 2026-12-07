import { TestBed } from '@angular/core/testing';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import {
  buildSyntheticStudioFrames,
  DeleteParticipantDataResponse,
  displaceIndexFinger,
  TrainingCatalogResponse,
  TutorEvaluateResponse,
} from './training.contracts';
import { TrainingStudioService } from './training-studio.service';

describe('TrainingStudioService', () => {
  it('loads catalog, evaluates tutor pose, and deletes participant data via configured fetch', async () => {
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

    const mockEval: TutorEvaluateResponse = {
      conceptId: 'VERB_HELP',
      mirrorTargetForLeftHanded: false,
      overallBand: 'Red',
      overallColorHex: '#EF4444',
      averageErrorDegrees: 14.2,
      maxErrorDegrees: 52.1,
      worstJointName: 'RightHandIndex1',
      serverEvaluationMs: 0.4,
      joints: [],
      redHints: ["Ajuste a articulação 'RightHandIndex1': desvio de 52.1° (acima de 25°)."],
    };

    const mockDelete: DeleteParticipantDataResponse = {
      participantId: 'user-1',
      deletedSamples: 1,
      deletedClips: 1,
    };

    const fetchMock = jest.fn(async (url: RequestInfo | URL, init?: RequestInit) => {
      const targetUrl = String(url);
      if (targetUrl.endsWith('/api/training/catalog')) {
        return {
          ok: true,
          status: 200,
          json: async () => mockCatalog,
          text: async () => JSON.stringify(mockCatalog),
        } as Response;
      }

      if (targetUrl.endsWith('/api/tutor/evaluate') && init?.method === 'POST') {
        return {
          ok: true,
          status: 200,
          json: async () => mockEval,
          text: async () => JSON.stringify(mockEval),
        } as Response;
      }

      if (targetUrl.includes('/api/training/participants/user-1') && init?.method === 'DELETE') {
        return {
          ok: true,
          status: 200,
          json: async () => mockDelete,
          text: async () => JSON.stringify(mockDelete),
        } as Response;
      }

      return {
        ok: false,
        status: 404,
        text: async () => 'Not found',
      } as Response;
    });

    TestBed.configureTestingModule({
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    });

    const service = TestBed.inject(TrainingStudioService);

    const catalog = await service.getCatalog('http://127.0.0.1:5050/');
    expect(catalog.concepts[0]?.conceptId).toBe('VERB_HELP');

    const frames = buildSyntheticStudioFrames(10);
    const displaced = displaceIndexFinger(frames[0].rightHandWorldLandmarks, 65);
    expect(displaced.length).toBe(63);

    const evaluated = await service.evaluateTutorPose('http://127.0.0.1:5050', {
      conceptId: 'VERB_HELP',
      studentHandWorldLandmarks: displaced,
      isLeftHand: false,
      mirrorTargetForLeftHanded: false,
    });
    expect(evaluated.overallBand).toBe('Red');
    expect(evaluated.overallColorHex).toBe('#EF4444');

    const deleted = await service.deleteParticipantData('http://127.0.0.1:5050', 'user-1');
    expect(deleted.deletedSamples).toBe(1);

    const deleteCall = fetchMock.mock.calls.find((c) =>
      String(c[0]).includes('/api/training/participants/user-1'),
    );
    const deleteHeaders = (deleteCall?.[1]?.headers ?? {}) as Record<string, string>;
    expect(deleteHeaders['X-SignBridge-Participant-Token']?.length).toBeGreaterThanOrEqual(16);
  });

  it('surfaces Retry-After hint when API returns 429 Too Many Requests', async () => {
    const fetchMock = jest.fn(async () => {
      return {
        ok: false,
        status: 429,
        headers: {
          get: (name: string) => (name === 'Retry-After' ? '15' : null),
        },
        text: async () => 'Too Many Requests',
      } as unknown as Response;
    });

    TestBed.configureTestingModule({
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    });

    const service = TestBed.inject(TrainingStudioService);
    await expect(service.getCatalog('http://127.0.0.1:5050')).rejects.toThrow('Aguarde 15s');
  });

  it('throws clear HTTP error when upload fails privacy check', async () => {
    const fetchMock = jest.fn(async () => {
      return {
        ok: false,
        status: 400,
        text: async () => 'LGPD consent required',
      } as Response;
    });

    TestBed.configureTestingModule({
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    });

    const service = TestBed.inject(TrainingStudioService);
    await expect(
      service.uploadSample('http://127.0.0.1:5050', {
        participantId: 'u1',
        conceptId: 'VERB_HELP',
        locale: 'LIBRAS-BR',
        consentAccepted: false,
        consentVersion: 'lgpd-v1',
        frames: [],
      }),
    ).rejects.toThrow('HTTP 400');
  });
});
