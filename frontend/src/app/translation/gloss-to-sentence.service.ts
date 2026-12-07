import { inject, Injectable } from '@angular/core';
import { buildHttpError } from '../config/http-error.utils';
import { GlossToSentenceRequest, GlossToSentenceResponse } from './gloss-to-sentence.contracts';
import { SIGNBRIDGE_FETCH_FN } from './text-to-sign.service';

@Injectable({ providedIn: 'root' })
export class GlossToSentenceService {
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);

  async synthesize(
    apiBaseUrl: string,
    request: GlossToSentenceRequest,
  ): Promise<GlossToSentenceResponse> {
    const normalizedBase = apiBaseUrl.replace(/\/+$/, '');
    const endpoint = `${normalizedBase}/api/translate/gloss-to-sentence`;

    const response = await this.fetchFn(endpoint, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
      },
      body: JSON.stringify(request),
    });

    if (!response.ok) {
      throw await buildHttpError(response, 'Falha ao sintetizar frase na Via 1');
    }

    return (await response.json()) as GlossToSentenceResponse;
  }
}
