import { ResolveFn, RedirectCommand, Router } from '@angular/router';
import { inject } from '@angular/core';
import { resolveConfiguredApiBaseUrl } from '../config/api-base-url';
import { Model } from './recognition';

export interface Pair {
  id: string;
  question: string;
  reply: string;
  answer: string;
}
export interface Unit {
  id: string;
  name: string;
  organization: string;
  zone: string;
  opens: string;
  closes: string;
  days: number;
  simulation: boolean;
  camera: boolean;
  version: string;
  items: Pair[];
  status: string;
  media: { clips: Record<string, string>; model: Model | null } | null;
}
export const loadUnit: ResolveFn<Unit> = async (route) => {
  const router = inject(Router);
  const id = route.paramMap.get('id') ?? 'demo';
  try {
    const response = await fetch(
      resolveConfiguredApiBaseUrl() + '/api/atendimento/unidades/' + encodeURIComponent(id),
      {
        cache: 'no-store',
        signal: AbortSignal.timeout(20000),
      },
    );
    if (response.ok) {
      const unit: Unit = await response.json();
      if (unit.id === id && unit.items.length) return unit;
    }
  } catch {
    // A QR code must never open the previous desk when a lookup fails.
  }
  return new RedirectCommand(router.parseUrl('/atendimento/indisponivel'));
};
