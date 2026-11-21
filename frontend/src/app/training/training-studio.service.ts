import { inject, Injectable } from '@angular/core';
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

@Injectable({ providedIn: 'root' })
export class TrainingStudioService {
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);

  getCatalog(apiBaseUrl: string): Promise<TrainingCatalogResponse> {
    return this.requestJson<TrainingCatalogResponse>(apiBaseUrl, '/api/training/catalog', {
      method: 'GET',
    });
  }

  listSamples(
    apiBaseUrl: string,
    participantId: string,
  ): Promise<readonly TrainingSampleSummary[]> {
    const query = encodeURIComponent(participantId.trim());
    return this.requestJson<readonly TrainingSampleSummary[]>(
      apiBaseUrl,
      `/api/training/samples?participantId=${query}`,
      { method: 'GET' },
    );
  }

  uploadSample(
    apiBaseUrl: string,
    request: TrainingSampleUploadRequest,
  ): Promise<TrainingSampleResponse> {
    return this.requestJson<TrainingSampleResponse>(apiBaseUrl, '/api/training/samples', {
      method: 'POST',
      headers: { 'Content-Type': 'application/json' },
      body: JSON.stringify(request),
    });
  }

  deleteParticipantData(
    apiBaseUrl: string,
    participantId: string,
  ): Promise<DeleteParticipantDataResponse> {
    const encoded = encodeURIComponent(participantId.trim());
    return this.requestJson<DeleteParticipantDataResponse>(
      apiBaseUrl,
      `/api/training/participants/${encoded}`,
      { method: 'DELETE' },
    );
  }

  getTutorReference(
    apiBaseUrl: string,
    conceptId: string,
    leftHanded: boolean,
  ): Promise<TutorReferenceResponse> {
    const encodedConcept = encodeURIComponent(conceptId.trim().toUpperCase());
    return this.requestJson<TutorReferenceResponse>(
      apiBaseUrl,
      `/api/tutor/reference/${encodedConcept}?leftHanded=${leftHanded ? 'true' : 'false'}`,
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

  private async requestJson<T>(apiBaseUrl: string, path: string, init: RequestInit): Promise<T> {
    const normalizedBase = apiBaseUrl.replace(/\/+$/, '');
    const normalizedPath = path.startsWith('/') ? path : `/${path}`;
    const response = await this.fetchFn(`${normalizedBase}${normalizedPath}`, init);

    if (!response.ok) {
      let detail = '';
      try {
        detail = await response.text();
      } catch {
        detail = '';
      }
      throw new Error(`HTTP ${response.status} em ${normalizedPath}${detail ? `: ${detail}` : ''}`);
    }

    return (await response.json()) as T;
  }
}
