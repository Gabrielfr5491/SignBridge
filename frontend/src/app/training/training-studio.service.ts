import { inject, Injectable } from '@angular/core';
import { buildHttpError } from '../config/http-error.utils';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import {
  DeleteParticipantDataResponse,
  TrainingCatalogResponse,
  TrainingSampleResponse,
  TrainingSampleSummary,
  TrainingSampleUploadRequest,
  TutorEvaluateRequest,
  TutorEvaluateResponse,
  TutorReferenceResponse,
} from './training.contracts';

const PARTICIPANT_TOKEN_HEADER = 'X-SignBridge-Participant-Token';

@Injectable({ providedIn: 'root' })
export class TrainingStudioService {
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);
  private readonly inMemoryTokens = new Map<string, string>();

  getCatalog(apiBaseUrl: string): Promise<TrainingCatalogResponse> {
    return this.requestJson<TrainingCatalogResponse>(apiBaseUrl, '/api/training/catalog', {
      method: 'GET',
    });
  }

  listSamples(
    apiBaseUrl: string,
    participantId: string,
  ): Promise<readonly TrainingSampleSummary[]> {
    const cleanId = participantId.trim();
    const query = encodeURIComponent(cleanId);
    return this.requestJson<readonly TrainingSampleSummary[]>(
      apiBaseUrl,
      `/api/training/samples?participantId=${query}`,
      {
        method: 'GET',
        headers: {
          [PARTICIPANT_TOKEN_HEADER]: this.getOrCreateParticipantToken(cleanId),
        },
      },
    );
  }

  uploadSample(
    apiBaseUrl: string,
    request: TrainingSampleUploadRequest,
  ): Promise<TrainingSampleResponse> {
    const cleanId = request.participantId.trim();
    return this.requestJson<TrainingSampleResponse>(apiBaseUrl, '/api/training/samples', {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
        [PARTICIPANT_TOKEN_HEADER]: this.getOrCreateParticipantToken(cleanId),
      },
      body: JSON.stringify(request),
    });
  }

  deleteParticipantData(
    apiBaseUrl: string,
    participantId: string,
  ): Promise<DeleteParticipantDataResponse> {
    const cleanId = participantId.trim();
    const encoded = encodeURIComponent(cleanId);
    return this.requestJson<DeleteParticipantDataResponse>(
      apiBaseUrl,
      `/api/training/participants/${encoded}`,
      {
        method: 'DELETE',
        headers: {
          [PARTICIPANT_TOKEN_HEADER]: this.getOrCreateParticipantToken(cleanId),
        },
      },
    );
  }

  getTutorReference(
    apiBaseUrl: string,
    conceptId: string,
    leftHanded: boolean,
    locale?: string,
  ): Promise<TutorReferenceResponse> {
    const encodedConcept = encodeURIComponent(conceptId.trim().toUpperCase());
    const localeParam = locale ? `&locale=${encodeURIComponent(locale)}` : '';
    return this.requestJson<TutorReferenceResponse>(
      apiBaseUrl,
      `/api/tutor/reference/${encodedConcept}?leftHanded=${leftHanded ? 'true' : 'false'}${localeParam}`,
      { method: 'GET' },
    );
  }

  evaluateTutorPose(
    apiBaseUrl: string,
    request: TutorEvaluateRequest,
  ): Promise<TutorEvaluateResponse> {
    return this.requestJson<TutorEvaluateResponse>(apiBaseUrl, '/api/tutor/evaluate', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(request),
    });
  }

  getOrCreateParticipantToken(participantId: string): string {
    const key = `sb_participant_token_${participantId}`;
    const existingMem = this.inMemoryTokens.get(participantId);
    if (existingMem) {
      return existingMem;
    }

    if (typeof window !== 'undefined' && typeof window.sessionStorage !== 'undefined') {
      try {
        const stored = window.sessionStorage.getItem(key);
        if (stored && stored.length >= 16) {
          this.inMemoryTokens.set(participantId, stored);
          return stored;
        }
      } catch {
        // Ignore storage restrictions and fall back to memory map.
      }
    }

    const generated = generateRandomHexToken(16);
    this.inMemoryTokens.set(participantId, generated);
    if (typeof window !== 'undefined' && typeof window.sessionStorage !== 'undefined') {
      try {
        window.sessionStorage.setItem(key, generated);
      } catch {
        // Non-fatal in private browsing or restricted contexts.
      }
    }

    return generated;
  }

  private async requestJson<T>(apiBaseUrl: string, path: string, init: RequestInit): Promise<T> {
    const normalizedBase = apiBaseUrl.replace(/\/+$/, '');
    const normalizedPath = path.startsWith('/') ? path : `/${path}`;
    const response = await this.fetchFn(`${normalizedBase}${normalizedPath}`, init);

    if (!response.ok) {
      throw await buildHttpError(response, `Falha em ${normalizedPath}`);
    }

    return (await response.json()) as T;
  }
}

function generateRandomHexToken(byteCount: number): string {
  const bytes = new Uint8Array(byteCount);
  if (typeof globalThis.crypto?.getRandomValues === 'function') {
    globalThis.crypto.getRandomValues(bytes);
  } else {
    for (let i = 0; i < bytes.length; i++) {
      bytes[i] = Math.floor(Math.random() * 256);
    }
  }
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0')).join('');
}
