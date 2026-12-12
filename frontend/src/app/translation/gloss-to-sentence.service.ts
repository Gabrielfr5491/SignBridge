import { inject, Injectable, NgZone } from '@angular/core';
import { buildHttpError } from '../config/http-error.utils';
import { GlossToSentenceRequest, GlossToSentenceResponse } from './gloss-to-sentence.contracts';
import { SIGNBRIDGE_FETCH_FN } from './text-to-sign.service';

const EXAMPLE_TIMEOUT_MS = 6000;

@Injectable({ providedIn: 'root' })
export class GlossToSentenceService {
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);
  private readonly zone = inject(NgZone);

  async synthesize(
    apiBaseUrl: string,
    request: GlossToSentenceRequest,
  ): Promise<GlossToSentenceResponse> {
    const normalizedBase = apiBaseUrl.replace(/\/+$/, '');
    const endpoint = `${normalizedBase}/api/translate/gloss-to-sentence`;

    const controller = new AbortController();
    const timer = this.zone.runOutsideAngular(() =>
      setTimeout(() => controller.abort(), EXAMPLE_TIMEOUT_MS),
    );
    try {
      const response = await this.fetchFn(endpoint, {
        method: 'POST',
        headers: {
          'Content-Type': 'application/json',
        },
        body: JSON.stringify(request),
        signal: controller.signal,
      });

      if (!response.ok) {
        throw await buildHttpError(response, 'Falha ao sintetizar frase na Via 1');
      }

      return (await response.json()) as GlossToSentenceResponse;
    } finally {
      clearTimeout(timer);
    }
  }
}
