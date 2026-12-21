import { AccessibilityComponent } from '../accessibility';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import { loadUnit, unavailable } from './unit';
import { Location } from '@angular/common';
import { readApiJson } from '../config/api-readiness';
import { CanActivateFn, Router, RouterLink, Routes } from '@angular/router';
import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { resolveConfiguredApiBaseUrl } from '../config/api-base-url';
import { BrandComponent } from './shared';

@Component({
  selector: 'sb-closed',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [AccessibilityComponent, WorkspaceHeadingComponent, BrandComponent, RouterLink],
  template: `<header class="sb-header">
      <div class="sb-bar"><sb-brand /><sb-accessibility /></div>
    </header>
    <main id="main-content" class="sb-workspace" tabindex="-1">
      <sb-workspace-heading
        title="Atendimento indisponível"
        icon="desk"
        [description]="
          retryPath
            ? 'Não foi possível conectar ao atendimento. Você pode tentar novamente.'
            : 'Esta unidade não está atendendo agora. Procure a recepção.'
        "
      />
      @if (retryPath) {
        <p><a class="btn" [href]="retryPath">Tentar novamente</a></p>
      }
      <a class="btn" routerLink="/demonstracao">Voltar à demonstração</a>
    </main>`,
})
class ClosedComponent {
  private readonly retry = (inject(Location).getState() as { retryPath?: unknown } | null)
    ?.retryPath;
  readonly retryPath =
    typeof this.retry === 'string' &&
    /^\/atendimento\/(?:admin|(?:recepcao|equipe)(?:\/[a-z0-9-]+)?)$/i.test(this.retry)
      ? this.retry
      : null;
}

const enabled: CanActivateFn = async (_route, state) => {
  const router = inject(Router);
  const configured = await readApiJson({
    base: resolveConfiguredApiBaseUrl(),
    path: '/api/atendimento/config',
    timeoutMs: 8000,
    decode: (value: unknown) => {
      const config = value as { enabled?: unknown } | null;
      return typeof config?.enabled === 'boolean' ? config : null;
    },
  });
  if (configured?.enabled === true) return true;
  if (configured?.enabled === false) return unavailable(router);
  return unavailable(router, state.url.split(/[?#]/)[0]);
};

export const pilotRoutes: Routes = [
  {
    path: 'atendimento/indisponivel',
    component: ClosedComponent,
    title: 'Atendimento indisponível | SignBridge',
  },
  {
    path: 'demonstracao/ao-vivo',
    title: 'Chamada de teste em Libras | SignBridge',
    loadComponent: () => import('./live').then((m) => m.LiveComponent),
  },
  {
    path: 'demonstracao/ensaio',
    title: 'Ensaio individual | SignBridge',
    loadComponent: () => import('./solo-conversation').then((m) => m.SoloConversationComponent),
  },
  {
    path: 'demonstracao',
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
    { path: 'atendimento/recepcao', staff: false, title: 'Recepção | SignBridge' },
    { path: 'atendimento/equipe', staff: true, title: 'Área da equipe | SignBridge' },
  ].flatMap(({ path, staff, title }) =>
    [path, path + '/:id'].map((route) => ({
      path: route,
      resolve: { unit: loadUnit },
      title: route === path ? 'Simulação em texto | SignBridge' : title,
      canActivate: [enabled],
      data: { staff },
      loadComponent: () => import('./desk').then((m) => m.DeskComponent),
    })),
  ),
];
