import { AccessibilityComponent } from './accessibility';
import {
  ChangeDetectionStrategy,
  Component,
  inject,
  OnDestroy,
  OnInit,
  signal,
} from '@angular/core';
import { NavigationEnd, Router, RouterLink, RouterOutlet } from '@angular/router';
import { BrandComponent } from './atendimento/shared';
import { filter, Subscription } from 'rxjs';
import { resolveSignBridgeApiBaseUrl } from './config/api-base-url';
import { ShellStatusService } from './config/shell-status.service';
import { SIGNBRIDGE_FETCH_FN } from './translation/text-to-sign.service';

type ShellRoute = 'landing' | 'translator' | 'training' | 'room' | 'atendimento' | 'demo';

@Component({
  selector: 'sb-root',
  standalone: true,
  imports: [AccessibilityComponent, RouterOutlet, RouterLink, BrandComponent],
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppComponent implements OnInit, OnDestroy {
  private readonly router = inject(Router, { optional: true });
  private readonly shellStatus = inject(ShellStatusService);
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);

  readonly menuOpen = signal(false);
  readonly activeRoute = signal<ShellRoute>(this.detectActiveRoute());
  readonly apiHealth = this.shellStatus.apiHealth;
  readonly supportNotice = signal('');
  readonly supportSummary = signal('');

  previewSafeDiagnostics(): void {
    // Deliberately exclude route URLs, query strings, phrases, room data and identifiers.
    const cameraSupport =
      typeof navigator !== 'undefined' &&
      typeof navigator.mediaDevices?.getUserMedia === 'function';
    const userAgent = typeof navigator === 'undefined' ? '' : navigator.userAgent;
    const browserVersion =
      userAgent.match(/(?:Edg|Firefox|Chrome|Version)\/[\d.]+/)?.[0] ?? 'não identificado';
    const healthLabels = { ready: 'disponível', checking: 'verificando', offline: 'indisponível' };
    const avatarLabel =
      this.shellStatus.avatarStageState() === 'unavailable'
        ? 'indisponível'
        : this.shellStatus.avatarStageState() === 'loading'
          ? 'não confirmado'
          : 'carregado';
    this.supportNotice.set('');
    this.supportSummary.set(
      [
        'SignBridge · Diagnóstico',
        'Navegador: ' + browserVersion,
        'Suporte do navegador à câmera: ' + (cameraSupport ? 'detectado' : 'não detectado'),
        'Serviço: ' + healthLabels[this.apiHealth()],
        'Avatar: ' + avatarLabel,
      ].join('\n'),
    );
  }

  async copySafeDiagnostics(): Promise<void> {
    if (!this.supportSummary()) return;
    try {
      await navigator.clipboard.writeText(this.supportSummary());
      this.supportNotice.set('Resumo copiado.');
    } catch {
      this.supportNotice.set('Não foi possível copiar. Selecione o resumo e copie manualmente.');
    }
  }

  private healthRequest: AbortController | null = null;
  private routerSubscription: Subscription | null = null;

  ngOnInit(): void {
    if (this.router) {
      this.routerSubscription = this.router.events
        .pipe(filter((event): event is NavigationEnd => event instanceof NavigationEnd))
        .subscribe((event) => {
          this.menuOpen.set(false);
          this.activeRoute.set(this.classifyUrl(event.urlAfterRedirects));
        });
    }

    if (typeof window !== 'undefined' && typeof globalThis.fetch === 'function') {
      void this.checkApiHealth();
    } else {
      this.shellStatus.apiHealth.set('ready');
    }
  }

  ngOnDestroy(): void {
    this.healthRequest?.abort();
    this.healthRequest = null;
    this.routerSubscription?.unsubscribe();
    this.routerSubscription = null;
  }

  skipToContent(event: Event): void {
    const main = document.getElementById('main-content');
    if (!main) return;
    event.preventDefault();
    main.setAttribute('tabindex', '-1');
    main.focus();
  }

  get publicOptions() {
    return Object.fromEntries(new URLSearchParams(this.navigationHref('/').slice(1)));
  }

  get cameraOptions() {
    return { ...this.publicOptions, mode: 'sign-to-text' };
  }

  navigationClick(
    event: MouseEvent,
    path: '/' | '/translator' | '/training' | '/room' | '/demonstracao',
    tab?: string,
  ): void {
    if (
      event.button !== 0 ||
      event.ctrlKey ||
      event.metaKey ||
      event.shiftKey ||
      event.altKey ||
      !this.router
    )
      return;
    event.preventDefault();
    this.navigateTo(path, tab);
  }

  navigateTo(
    path: '/' | '/translator' | '/training' | '/room' | '/demonstracao',
    tab?: string,
  ): void {
    this.menuOpen.set(false);
    this.activeRoute.set(this.classifyUrl(path));
    void this.router?.navigateByUrl(this.navigationHref(path, tab));
  }

  navigationHref(
    path: '/' | '/translator' | '/training' | '/room' | '/demonstracao',
    tab?: string,
  ): string {
    const params =
      typeof window !== 'undefined'
        ? new URLSearchParams(window.location.search)
        : new URLSearchParams();
    // Carry only public development options; never leak a room invitation to other routes.
    const next = new URLSearchParams();
    for (const name of ['api', 'webgl']) {
      const value = params.get(name);
      if (value) next.set(name, value);
    }
    if (tab) next.set('tab', tab);
    return path + (next.size ? '?' + next.toString() : '');
  }

  async checkApiHealth(): Promise<void> {
    this.healthRequest?.abort();
    const request = new AbortController();
    this.healthRequest = request;
    this.shellStatus.apiHealth.set('checking');
    this.shellStatus.cameraModels.set({ libras: null, asl: null });
    let timeout: ReturnType<typeof setTimeout> | undefined;
    const stillChecking = () =>
      this.healthRequest === request && this.shellStatus.apiHealth() === 'checking';
    try {
      const normalized = resolveSignBridgeApiBaseUrl().replace(/\/+$/, '');
      const result = await Promise.race([
        this.fetchFn(normalized + '/health', { method: 'GET', signal: request.signal }).then(
          async (res) => {
            if (!res.ok || typeof res.json !== 'function') return { ok: res.ok, onnx: null };
            const payload: unknown = await res.json().catch(() => null);
            const raw = payload as {
              onnx?: { librasLoaded?: unknown; aslLoaded?: unknown };
            } | null;
            return { ok: res.ok, onnx: raw?.onnx ?? null };
          },
        ),
        new Promise<null>((resolve) => {
          timeout = setTimeout(() => {
            request.abort();
            resolve(null);
          }, 6000);
        }),
      ]);
      if (this.healthRequest === request && result?.ok) {
        const asFlag = (value: unknown) => (typeof value === 'boolean' ? value : null);
        this.shellStatus.cameraModels.set({
          libras: asFlag(result.onnx?.librasLoaded),
          asl: asFlag(result.onnx?.aslLoaded),
        });
      }
      if (stillChecking()) this.shellStatus.apiHealth.set(result?.ok ? 'ready' : 'offline');
    } catch {
      if (stillChecking()) this.shellStatus.apiHealth.set('offline');
    } finally {
      clearTimeout(timeout);
      if (this.healthRequest === request) this.healthRequest = null;
    }
  }

  private detectActiveRoute(): ShellRoute {
    if (this.router?.url) {
      return this.classifyUrl(this.router.url);
    }

    return typeof window !== 'undefined'
      ? this.classifyUrl(`${window.location.pathname}${window.location.search}`)
      : 'landing';
  }

  private classifyUrl(url: string): ShellRoute {
    if (url.startsWith('/demonstracao')) return 'demo';
    if (url.startsWith('/atendimento')) return 'atendimento';
    if (url.startsWith('/training')) {
      return 'training';
    }
    if (url.startsWith('/room')) {
      return 'room';
    }
    if (url.startsWith('/translator')) {
      return 'translator';
    }
    const queryStart = url.indexOf('?');
    if (queryStart >= 0) {
      const params = new URLSearchParams(url.slice(queryStart + 1));
      if (params.has('autostart') || params.has('mode') || params.has('phrase')) {
        return 'translator';
      }
    }
    return 'landing';
  }
}
