import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  computed,
  ElementRef,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { scenarios } from '../atendimento/scenarios';
import { IconComponent } from '../atendimento/shared';
import { Router, RouterLink } from '@angular/router';
import { ShellStatusService } from '../config/shell-status.service';
import { findTutorLesson, TUTOR_REVIEWED_LESSONS } from '../training/tutor-lessons.catalog';
import {
  AVAILABLE_VIDEO_DEMO_PHRASES,
  FEATURED_DEMO_PHRASE,
  findLocalLibrasDemo,
} from '../translation/libras-demo-catalog';

@Component({
  selector: 'sb-landing-page',
  standalone: true,
  imports: [IconComponent, RouterLink],
  templateUrl: './landing-page.component.html',
  styleUrl: './landing-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPageComponent {
  readonly scenarios = scenarios;
  private readonly router = inject(Router, { optional: true });
  private readonly shellStatus = inject(ShellStatusService);
  private readonly changeDetector = inject(ChangeDetectorRef);

  private readonly demoVideoRef = viewChild<ElementRef<HTMLVideoElement>>('landingDemoVideo');

  readonly exampleDraft = signal('Quero água, por favor.');
  readonly exampleConfirmed = signal('');

  editExample(value: string): void {
    this.exampleDraft.set(value);
    this.exampleConfirmed.set('');
  }

  confirmExample(event: Event): void {
    event.preventDefault();
    const message = this.exampleDraft().trim();
    if (message) this.exampleConfirmed.set(message);
  }

  readonly demoPhrases = AVAILABLE_VIDEO_DEMO_PHRASES;

  readonly selectedPhrase = signal<string>(this.restoreDemoPhrase());
  readonly isVideoPlayingVisible = signal(false);
  readonly hasDemoVideoError = signal(false);

  readonly activeDemo = computed(
    () =>
      findLocalLibrasDemo(this.selectedPhrase(), 'LIBRAS-BR') ??
      findLocalLibrasDemo(FEATURED_DEMO_PHRASE, 'LIBRAS-BR')!,
  );

  readonly demoLesson = computed(
    () => findTutorLesson(this.activeDemo().featuredTutorConceptId) ?? TUTOR_REVIEWED_LESSONS[0],
  );
  readonly health = this.shellStatus.apiHealth;
  readonly isApiOffline = computed(() => this.shellStatus.apiHealth() === 'offline');

  private restoreDemoPhrase(): string {
    try {
      const saved = sessionStorage.getItem('signbridge:home-example');
      if (saved && AVAILABLE_VIDEO_DEMO_PHRASES.includes(saved)) return saved;
    } catch {
      /* storage is optional */
    }
    return FEATURED_DEMO_PHRASE;
  }

  selectDemoPhrase(phrase: string): void {
    this.selectedPhrase.set(phrase);
    try {
      sessionStorage.setItem('signbridge:home-example', phrase);
    } catch {
      /* storage is optional */
    }
    if (this.isVideoPlayingVisible()) {
      this.playDemoVideo(false);
    }
  }

  playDemoVideo(moveFocus = true): void {
    const wasVisible = this.isVideoPlayingVisible();
    const shouldReload = this.hasDemoVideoError();
    this.hasDemoVideoError.set(false);
    this.isVideoPlayingVisible.set(true);

    // Mount the player while this click still counts as a user gesture.
    this.changeDetector.detectChanges();
    const video = this.demoVideoRef()?.nativeElement;
    if (!video) return;

    if (shouldReload) {
      video.load();
    } else if (wasVisible && video.currentTime > 0) {
      video.currentTime = 0;
    }
    if (moveFocus) video.focus();
    void video.play().catch(() => {
      // A rejected autoplay attempt is not a file error; leave manual controls usable.
      if (video.error) this.onDemoVideoError();
    });
  }

  onExampleToggle(open: boolean): void {
    if (!open) {
      this.demoVideoRef()?.nativeElement.pause();
      this.isVideoPlayingVisible.set(false);
      this.hasDemoVideoError.set(false);
    }
  }

  onDemoVideoError(): void {
    this.hasDemoVideoError.set(true);
  }

  openRoute(
    path: '/translator' | '/training' | '/room',
    extraQuery: Record<string, string> = {},
  ): void {
    if (!this.router) {
      return;
    }
    const queryParams = this.buildPreservedQueryParams(extraQuery);
    void this.router.navigate([path], { queryParams });
  }

  private buildPreservedQueryParams(extraQuery: Record<string, string>): Record<string, string> {
    const params =
      typeof window !== 'undefined'
        ? new URLSearchParams(window.location.search)
        : new URLSearchParams();
    const result: Record<string, string> = { ...extraQuery };
    const apiParam = params.get('api');
    if (apiParam) {
      result['api'] = apiParam;
    }
    const webglParam = params.get('webgl');
    if (webglParam) {
      result['webgl'] = webglParam;
    }
    return result;
  }
}
