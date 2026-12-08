import {
  ChangeDetectionStrategy,
  Component,
  inject,
  OnDestroy,
  OnInit,
  signal,
} from '@angular/core';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, Subscription } from 'rxjs';
import { resolveSignBridgeApiBaseUrl } from './config/api-base-url';
import { ShellStatusService } from './config/shell-status.service';
import { SIGNBRIDGE_FETCH_FN } from './translation/text-to-sign.service';

@Component({
  selector: 'sb-root',
  standalone: true,
  imports: [RouterOutlet],
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppComponent implements OnInit, OnDestroy {
  private readonly router = inject(Router, { optional: true });
  private readonly shellStatus = inject(ShellStatusService);
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);

  readonly title = signal('SignBridge 3D');
  readonly activeRoute = signal<'translator' | 'training' | 'room'>(this.detectActiveRoute());
  readonly apiHealth = this.shellStatus.apiHealth;

  private routerSubscription: Subscription | null = null;

  ngOnInit(): void {
    if (this.router) {
      this.routerSubscription = this.router.events
        .pipe(filter((event): event is NavigationEnd => event instanceof NavigationEnd))
        .subscribe((event) => {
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
    this.routerSubscription?.unsubscribe();
    this.routerSubscription = null;
  }

  navigateTo(path: '/' | '/training' | '/room', tab?: string): void {
    this.activeRoute.set(this.classifyUrl(path));
    if (!this.router) {
      return;
    }

    const params =
      typeof window !== 'undefined'
        ? new URLSearchParams(window.location.search)
        : new URLSearchParams();
    if (tab) {
      params.set('tab', tab);
    } else {
      params.delete('tab');
      params.delete('concept');
      params.delete('fromPhrase');
    }
    const serialized = params.toString();
    const targetUrl = serialized ? `${path}?${serialized}` : path;
    void this.router.navigateByUrl(targetUrl);
  }

  async checkApiHealth(): Promise<void> {
    this.shellStatus.apiHealth.set('checking');
    try {
      const normalized = resolveSignBridgeApiBaseUrl().replace(/\/+$/, '');
      const res = await this.fetchFn(`${normalized}/health`, { method: 'GET' });
      this.shellStatus.apiHealth.set(res.ok ? 'ready' : 'offline');
    } catch {
      this.shellStatus.apiHealth.set('offline');
    }
  }

  private detectActiveRoute(): 'translator' | 'training' | 'room' {
    if (this.router?.url) {
      return this.classifyUrl(this.router.url);
    }

    return typeof window !== 'undefined'
      ? this.classifyUrl(window.location.pathname)
      : 'translator';
  }

  private classifyUrl(url: string): 'translator' | 'training' | 'room' {
    if (url.startsWith('/training')) {
      return 'training';
    }
    if (url.startsWith('/room')) {
      return 'room';
    }
    return 'translator';
  }
}
