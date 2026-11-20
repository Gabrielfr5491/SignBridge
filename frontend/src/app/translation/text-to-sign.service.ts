import { inject, Injectable, InjectionToken } from '@angular/core';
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

  async translate(apiBaseUrl: string, request: TextToSignRequest): Promise<TextToSignResponse> {
    const normalizedBase = apiBaseUrl.replace(/\/+$/, '');
    const endpoint = `${normalizedBase}/api/translate/text-to-sign`;

    const response = await this.fetchFn(endpoint, {
      method: 'POST',
      headers: {
        'Content-Type': 'application/json',
      },
      body: JSON.stringify(request),
    });

    if (!response.ok) {
      let detail = '';
      try {
        detail = await response.text();
      } catch {
        detail = '';
      }
      throw new Error(
        `Falha ao traduzir texto para sinais (HTTP ${response.status})${detail ? `: ${detail}` : ''}`,
      );
    }

    return (await response.json()) as TextToSignResponse;
  }
}
