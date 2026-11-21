import { TestBed } from '@angular/core/testing';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import {
  buildTriagePresetPayload,
  DEFAULT_TRIAGE_DISCLAIMER,
  MedicalTriageHttpResponse,
  MedicalTriageService,
} from './medical-triage.service';

describe('MedicalTriageService', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('rejects evaluation locally when LGPD consent is not accepted', async () => {
    const fetchMock = jest.fn();
    TestBed.configureTestingModule({
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    });

    const service = TestBed.inject(MedicalTriageService);
    const preset = buildTriagePresetPayload('left-chest');

    await expect(
      service.evaluate('http://127.0.0.1:5050', {
        consentAccepted: false,
        consentVersion: 'lgpd-v1',
        ...preset,
      }),
    ).rejects.toThrow('LGPD');
    expect(fetchMock).not.toHaveBeenCalled();
  });

  it('posts only landmarks and 52 numerical blendshapes without raw media fields', async () => {
    const mockResponse: MedicalTriageHttpResponse = {
      region: 'LeftChest',
      distance: 0,
      regionRadius: 0.3,
      isColliding: true,
      painScore: 0.78,
      shouldAlert: true,
      requiresHumanConfirmation: true,
      disclaimer: DEFAULT_TRIAGE_DISCLAIMER,
      suggestedPrompt: 'Possível dor torácica esquerda — confirmar com o paciente.',
    };

    const fetchMock = jest.fn(async () => ({
      ok: true,
      status: 200,
      json: async () => mockResponse,
      text: async () => JSON.stringify(mockResponse),
    })) as unknown as typeof fetch;

    TestBed.configureTestingModule({
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    });

    const service = TestBed.inject(MedicalTriageService);
    const preset = buildTriagePresetPayload('left-chest');

    const result = await service.evaluate('http://127.0.0.1:5050/', {
      consentAccepted: true,
      consentVersion: 'lgpd-v1',
      ...preset,
    });

    expect(result.shouldAlert).toBe(true);
    expect(result.region).toBe('LeftChest');
    expect(result.requiresHumanConfirmation).toBe(true);
    expect(fetchMock).toHaveBeenCalledTimes(1);

    const [, init] = fetchMock.mock.calls[0] as [string, RequestInit];
    const parsedBody = JSON.parse(String(init.body)) as Record<string, unknown>;
    expect(Object.keys(parsedBody).sort()).toEqual([
      'consentAccepted',
      'consentVersion',
      'faceBlendshapes',
      'handPositionGltf',
    ]);
    expect((parsedBody['faceBlendshapes'] as number[]).length).toBe(52);
  });
});
