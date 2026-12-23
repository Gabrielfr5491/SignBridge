import { Cloud } from './account/cloud';
import { AccessibilityComponent } from './accessibility';
import {
  ChangeDetectionStrategy,
  Component,
  inject,
  OnDestroy,
  OnInit,
  signal,
} from '@angular/core';
import {
  NavigationCancel,
  NavigationEnd,
  NavigationError,
  NavigationSkipped,
  NavigationStart,
  Router,
  RouterLink,
  RouterOutlet,
} from '@angular/router';
import { BrandComponent } from './atendimento/shared';
import { Subscription } from 'rxjs';
import { readApiJson } from './config/api-readiness';
import { resolveSignBridgeApiBaseUrl } from './config/api-base-url';
import { ShellStatusService } from './config/shell-status.service';
import { SIGNBRIDGE_FETCH_FN } from './translation/text-to-sign.service';

type ShellRoute =
  | 'landing'
  | 'translator'
  | 'training'
  | 'room'
  | 'atendimento'
  | 'demo'
  | 'live'
  | 'account'
  | 'invite'
  | 'queue'
  | 'record';

@Component({
  selector: 'sb-root',
  standalone: true,
  imports: [AccessibilityComponent, RouterOutlet, RouterLink, BrandComponent],
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: {
    '(window:offline)': 'markOffline()',
    '(window:online)': 'recheckWhenVisible()',
    '(document:visibilitychange)': 'recheckWhenVisible()',
  },
})
export class AppComponent implements OnInit, OnDestroy {
  private readonly router = inject(Router, { optional: true });
  private readonly shellStatus = inject(ShellStatusService);
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);

  readonly cloud = inject(Cloud);
  readonly menuOpen = signal(false);
  readonly attendancePending = signal(false);
  readonly activeRoute = signal<ShellRoute>(this.detectActiveRoute());
  readonly apiHealth = this.shellStatus.apiHealth;
  readonly manualRecheckUsed = signal(false);
  readonly supportNotice = signal('');
  readonly supportSummary = signal('');

  previewSafeDiagnostics(): void {
    // Deliberately exclude route URLs, query strings, phrases, room data and identifiers.
    const cameraSupport =
      typeof navigator !== 'undefined' &&
      typeof navigator.mediaDevices?.getUserMedia === 'function';
    const userAgent = typeof navigator === 'undefined' ? '' : navigator.userAgent;
    const customApi =
      typeof window !== 'undefined' &&
      !!new URLSearchParams(window.location.search).get('api')?.trim();
    const browserOnline = typeof navigator === 'undefined' ? null : navigator.onLine;
    const browserVersion =
      userAgent.match(/(?:Edg|Firefox|Chrome|Version)\/[\d.]+/)?.[0] ?? 'não identificado';
    const healthLabels = {
      ready: 'disponível',
      checking: 'verificando',
      starting: 'iniciando',
      offline: 'indisponível',
    };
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
        'Endereço da API: ' + (customApi ? 'personalizado pelo link' : 'padrão do site'),
        'Rede segundo o navegador: ' +
          (browserOnline === null
            ? 'não identificada'
            : browserOnline
              ? 'conectada'
              : 'desconectada'),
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
      this.routerSubscription = this.router.events.subscribe((event) => {
        if (event instanceof NavigationStart) {
          this.attendancePending.set(
            /^\/atendimento\/(recepcao|equipe|admin)(?:[/?#]|$)/.test(event.url),
          );
        } else if (event instanceof NavigationEnd) {
          this.attendancePending.set(false);
          this.menuOpen.set(false);
          this.activeRoute.set(this.classifyUrl(event.urlAfterRedirects));
        } else if (
          event instanceof NavigationCancel ||
          event instanceof NavigationError ||
          event instanceof NavigationSkipped
        ) {
          this.attendancePending.set(false);
        }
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
    path: '/' | '/translator' | '/training' | '/room' | '/demonstracao' | '/convite',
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
    path: '/' | '/translator' | '/training' | '/room' | '/demonstracao' | '/convite',
    tab?: string,
  ): void {
    this.menuOpen.set(false);
    this.activeRoute.set(this.classifyUrl(path));
    void this.router?.navigateByUrl(this.navigationHref(path, tab));
  }

  navigationHref(
    path: '/' | '/translator' | '/training' | '/room' | '/demonstracao' | '/convite',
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

  markOffline(): void {
    this.healthRequest?.abort();
    this.healthRequest = null;
    this.shellStatus.cameraModels.set({ libras: null, asl: null });
    this.shellStatus.apiHealth.set('offline');
  }

  recheckWhenVisible(): void {
    if (
      this.apiHealth() === 'offline' &&
      !this.healthRequest &&
      document.visibilityState === 'visible' &&
      navigator.onLine
    ) {
      void this.checkApiHealth();
    }
  }

  retryApiHealth(): void {
    if (this.healthRequest) return;
    this.manualRecheckUsed.set(true);
    void this.checkApiHealth();
  }

  async checkApiHealth(): Promise<void> {
    if (typeof navigator !== 'undefined' && navigator.onLine === false) {
      this.markOffline();
      return;
    }
    this.healthRequest?.abort();
    const request = new AbortController();
    this.healthRequest = request;
    this.shellStatus.apiHealth.set('checking');
    this.shellStatus.cameraModels.set({ libras: null, asl: null });
    const base = resolveSignBridgeApiBaseUrl();
    const data = await readApiJson({
      base,
      path: '/health',
      fetchFn: this.fetchFn,
      timeoutMs: 6000,
      signal: request.signal,
      onWait: () => {
        if (this.healthRequest === request && this.apiHealth() !== 'ready') {
          this.shellStatus.apiHealth.set('starting');
        }
      },
      decode: (value) => {
        if (!value || typeof value !== 'object') return null;
        const health = value as {
          status?: unknown;
          onnx?: { librasLoaded?: unknown; aslLoaded?: unknown };
        };
        return health.status === 'ok' ? health : null;
      },
    });
    if (this.healthRequest !== request) return;
    this.healthRequest = null;
    if (data) {
      const asFlag = (value: unknown) => (typeof value === 'boolean' ? value : null);
      this.shellStatus.cameraModels.set({
        libras: asFlag(data.onnx?.librasLoaded),
        asl: asFlag(data.onnx?.aslLoaded),
      });
      this.shellStatus.confirmApiReady(base);
    } else if (this.apiHealth() !== 'ready') {
      this.shellStatus.apiHealth.set('offline');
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
    if (url.startsWith('/conta')) return 'account';
    if (url.startsWith('/fila/')) return 'queue';
    if (url.startsWith('/convite')) return 'invite';
    if (url.startsWith('/gravar')) return 'record';
    if (url.startsWith('/demonstracao/ao-vivo')) return 'live';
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
