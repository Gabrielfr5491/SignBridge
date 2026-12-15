import { loadUnit } from './unit';
import { CanActivateFn, Router, Routes } from '@angular/router';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { resolveConfiguredApiBaseUrl } from '../config/api-base-url';
import { BrandComponent } from './shared';

@Component({
  selector: 'sb-closed',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [BrandComponent],
  template: `<main id="main-content" class="shell" tabindex="-1">
    <sb-brand />
    <h1>Atendimento indisponível</h1>
    <p>Esta unidade não está atendendo agora. Procure a recepção.</p>
  </main>`,
})
class ClosedComponent {}

const enabled: CanActivateFn = async () => {
  const router = inject(Router);
  try {
    const res = await fetch(resolveConfiguredApiBaseUrl() + '/api/atendimento/config', {
      cache: 'no-store',
      signal: AbortSignal.timeout(8000),
    });
    if (res.ok && (await res.json()).enabled === true) return true;
  } catch {
    // An unreachable unit must fail closed.
  }
  return router.parseUrl('/atendimento/indisponivel');
};

export const pilotRoutes: Routes = [
  {
    path: 'atendimento/indisponivel',
    component: ClosedComponent,
    title: 'Atendimento indisponível',
  },
  {
    path: 'demonstracao',
    canActivate: [enabled],
    title: 'Demonstração | SignBridge',
    loadComponent: () => import('./demo').then((m) => m.DemoComponent),
  },
  {
    path: 'atendimento/admin',
    canActivate: [enabled],
    title: 'Administração | SignBridge',
    loadComponent: () => import('./admin').then((m) => m.AdminComponent),
  },
  ...[
    { path: 'atendimento/recepcao', staff: false, title: 'Atendimento em Libras | SignBridge' },
    { path: 'atendimento/equipe', staff: true, title: 'Área da equipe | SignBridge' },
  ].flatMap(({ path, staff, title }) =>
    [path, path + '/:id'].map((route) => ({
      path: route,
      resolve: { unit: loadUnit },
      title,
      canActivate: [enabled],
      data: { staff },
      loadComponent: () => import('./desk').then((m) => m.DeskComponent),
    })),
  ),
];
