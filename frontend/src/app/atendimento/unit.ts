import { ResolveFn, RedirectCommand, Router } from '@angular/router';
import { inject } from '@angular/core';
import { readApiJson } from '../config/api-readiness';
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
export function unavailable(router: Router, retryPath?: string): RedirectCommand {
  return new RedirectCommand(router.parseUrl('/atendimento/indisponivel'), {
    state: { retryPath },
  });
}

export const loadUnit: ResolveFn<Unit> = async (route, state) => {
  const router = inject(Router);
  const id = route.paramMap.get('id') ?? 'demo';
  const unit = await readApiJson({
    base: resolveConfiguredApiBaseUrl(),
    path: '/api/atendimento/unidades/' + encodeURIComponent(id),
    timeoutMs: 20_000,
    decode: (value: unknown) => {
      const unit = value as Unit | null;
      return unit?.id === id && Array.isArray(unit.items) && unit.items.length > 0 ? unit : null;
    },
  });
  // Never show a previous unit or allow access if the configured API did not verify this unit.
  return unit ?? unavailable(router, state.url.split(/[?#]/)[0]);
};
