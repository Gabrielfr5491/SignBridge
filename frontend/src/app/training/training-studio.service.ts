import { inject, Injectable } from '@angular/core';
import { buildHttpError } from '../config/http-error.utils';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import {
  TrainingCatalogResponse,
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
