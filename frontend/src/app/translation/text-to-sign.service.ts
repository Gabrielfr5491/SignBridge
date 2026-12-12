import { inject, Injectable, InjectionToken } from '@angular/core';
import { buildHttpError } from '../config/http-error.utils';
import { TextToSignRequest, TextToSignResponse } from './text-to-sign.contracts';

export type FetchFunction = typeof fetch;

export const SIGNBRIDGE_FETCH_FN = new InjectionToken<FetchFunction>('SIGNBRIDGE_FETCH_FN', {
  providedIn: 'root',
  factory: () => {
    if (typeof globalThis.fetch === 'function') {
      return globalThis.fetch.bind(globalThis);
    }
    return () => Promise.reject(new Error('Fetch API indisponível neste ambiente.'));
  },
});

@Injectable({ providedIn: 'root' })
export class TextToSignService {
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);

  async translate(
    apiBaseUrl: string,
    request: TextToSignRequest,
    signal?: AbortSignal,
  ): Promise<TextToSignResponse> {
    const normalizedBase = apiBaseUrl.replace(/\/+$/, '');
    const endpoint = `${normalizedBase}/api/translate/text-to-sign`;

    const response = await this.fetchFn(endpoint, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
      },
      body: JSON.stringify(request),
      ...(signal ? { signal } : {}),
    });

    if (!response.ok) {
      throw await buildHttpError(response, 'Falha ao traduzir texto para sinais');
    }

    return (await response.json()) as TextToSignResponse;
  }
}
