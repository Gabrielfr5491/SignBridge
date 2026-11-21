import { inject, Injectable } from '@angular/core';
import { ARKIT_52_BLENDSHAPES, ARKIT_INDEX_BY_NAME } from '../contracts/arkit-blendshapes';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';

export const DEFAULT_TRIAGE_DISCLAIMER =
  'Apoio à comunicação clínica: este sistema não realiza diagnóstico médico nem substitui avaliação profissional. Confirmação humana obrigatória.';

export type TriagePresetKey = 'left-chest' | 'head' | 'abdomen' | 'clear';

export interface MedicalTriageHttpRequest {
  consentAccepted: boolean;
  consentVersion: string;
  handPositionGltf: readonly [number, number, number];
  faceBlendshapes: readonly number[];
}

export interface MedicalTriageHttpResponse {
  region: string;
  distance: number;
  regionRadius: number;
  isColliding: boolean;
  painScore: number;
  shouldAlert: boolean;
  requiresHumanConfirmation: boolean;
  disclaimer: string;
  suggestedPrompt?: string | null;
}

function setChannel(weights: number[], name: string, value: number): void {
  const index = ARKIT_INDEX_BY_NAME.get(name);
  if (index !== undefined) {
    weights[index] = Math.min(1, Math.max(0, value));
  }
}

export function buildPainBlendshapes52(): number[] {
  const weights = new Array<number>(ARKIT_52_BLENDSHAPES.length).fill(0);
  setChannel(weights, 'browDownLeft', 0.85);
  setChannel(weights, 'browDownRight', 0.85);
  setChannel(weights, 'eyeSquintLeft', 0.8);
  setChannel(weights, 'eyeSquintRight', 0.8);
  setChannel(weights, 'mouthStretchLeft', 0.7);
  setChannel(weights, 'mouthStretchRight', 0.7);
  return weights;
}

export function buildTriagePresetPayload(
  preset: TriagePresetKey,
): Omit<MedicalTriageHttpRequest, 'consentAccepted' | 'consentVersion'> {
  switch (preset) {
    case 'left-chest':
      return {
        handPositionGltf: [-0.22, -0.35, 0.1],
        faceBlendshapes: buildPainBlendshapes52(),
      };
    case 'head':
      return {
        handPositionGltf: [0, 0.42, 0.12],
        faceBlendshapes: buildPainBlendshapes52(),
      };
    case 'abdomen':
      return {
        handPositionGltf: [0, -0.82, 0.12],
        faceBlendshapes: buildPainBlendshapes52(),
      };
    case 'clear':
    default:
      return {
        handPositionGltf: [0.65, 0.1, 0.5],
        faceBlendshapes: new Array<number>(ARKIT_52_BLENDSHAPES.length).fill(0),
      };
  }
}

@Injectable({ providedIn: 'root' })
export class MedicalTriageService {
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);

  async evaluate(
    apiBaseUrl: string,
    request: MedicalTriageHttpRequest,
  ): Promise<MedicalTriageHttpResponse> {
    if (!request.consentAccepted) {
      throw new Error('Consentimento explícito (LGPD) é obrigatório antes da triagem.');
    }

    const baseUrl = apiBaseUrl.replace(/\/+$/, '');
    const payload: MedicalTriageHttpRequest = {
      consentAccepted: true,
      consentVersion: request.consentVersion || 'lgpd-v1',
      handPositionGltf: request.handPositionGltf,
      faceBlendshapes: request.faceBlendshapes,
    };

    const response = await this.fetchFn(`${baseUrl}/api/triage/evaluate`, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
      },
      body: JSON.stringify(payload),
    });

    if (!response.ok) {
      const detail = await response.text().catch(() => '');
      throw new Error(
        `Falha ao avaliar suporte à triagem clínica (HTTP ${response.status})${detail ? `: ${detail}` : ''}`,
      );
    }

    return (await response.json()) as MedicalTriageHttpResponse;
  }
}
