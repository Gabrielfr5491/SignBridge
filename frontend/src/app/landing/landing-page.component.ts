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
import { Router } from '@angular/router';
import { ShellStatusService } from '../config/shell-status.service';
import {
  displaceIndexFinger,
  HAND_CONNECTIONS,
  TutorEvaluateResponse,
} from '../training/training.contracts';
import { FeatureGuideComponent } from '../guides/feature-guide.component';
import { TutorHandOverlayComponent } from '../training/tutor-hand-overlay.component';
import { findTutorLesson, TUTOR_REVIEWED_LESSONS } from '../training/tutor-lessons.catalog';
import {
  evaluateTutorPoseLocally,
  getLocalReferenceHandMediaPipe,
} from '../training/tutor-local-evaluator';
import {
  AVAILABLE_VIDEO_DEMO_PHRASES,
  FEATURED_DEMO_PHRASE,
  findLocalLibrasDemo,
} from '../translation/libras-demo-catalog';

@Component({
  selector: 'sb-landing-page',
  standalone: true,
  imports: [FeatureGuideComponent, TutorHandOverlayComponent],
  templateUrl: './landing-page.component.html',
  styleUrl: './landing-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPageComponent {
  private readonly router = inject(Router, { optional: true });
  private readonly shellStatus = inject(ShellStatusService);
  private readonly changeDetector = inject(ChangeDetectorRef);

  private readonly demoVideoRef = viewChild<ElementRef<HTMLVideoElement>>('landingDemoVideo');
  private readonly tutorSectionRef = viewChild<ElementRef<HTMLElement>>('landingTutorSection');

  readonly demoPhrases = AVAILABLE_VIDEO_DEMO_PHRASES;
  readonly reviewedLessons = TUTOR_REVIEWED_LESSONS;

  readonly selectedPhrase = signal<string>(this.restoreDemoPhrase());
  readonly isVideoPlayingVisible = signal(false);
  readonly hasDemoVideoError = signal(false);
  readonly demoPlaying = signal(false);
  readonly demoSlow = signal(false);
  readonly demoCaptions = signal(true);

  readonly activeDemo = computed(
    () =>
      findLocalLibrasDemo(this.selectedPhrase(), 'LIBRAS-BR') ??
      findLocalLibrasDemo(FEATURED_DEMO_PHRASE, 'LIBRAS-BR')!,
  );

  readonly selectedConceptId = signal<string>(this.activeDemo().featuredTutorConceptId);
  readonly activeLesson = computed(
    () => findTutorLesson(this.selectedConceptId()) ?? TUTOR_REVIEWED_LESSONS[0],
  );

  readonly referenceLandmarks = computed<readonly number[]>(() =>
    getLocalReferenceHandMediaPipe(this.selectedConceptId(), false, 'LIBRAS-BR'),
  );
  readonly demoLesson = computed(
    () => findTutorLesson(this.activeDemo().featuredTutorConceptId) ?? TUTOR_REVIEWED_LESSONS[0],
  );

  readonly handPreviewPoints = computed(() => {
    const positions = getLocalReferenceHandMediaPipe(
      this.demoLesson().conceptId,
      false,
      'LIBRAS-BR',
    );
    const points = Array.from({ length: 21 }, (_, i) => ({
      x: positions[i * 3],
      y: positions[i * 3 + 1],
    }));
    const xs = points.map((p) => p.x);
    const ys = points.map((p) => p.y);
    const left = Math.min(...xs);
    const top = Math.min(...ys);
    const width = Math.max(...xs) - left;
    const height = Math.max(...ys) - top;
    const scale = Math.min(250 / Math.max(width, 0.001), 156 / Math.max(height, 0.001));
    const x0 = (360 - width * scale) / 2;
    const y0 = (210 - height * scale) / 2;
    return points.map((p) => ({
      x: x0 + (p.x - left) * scale,
      y: y0 + (p.y - top) * scale,
    }));
  });

  readonly handPreviewConnections = HAND_CONNECTIONS;

  readonly studentLandmarks = signal<readonly number[]>([]);
  readonly tutorEvaluation = signal<TutorEvaluateResponse | null>(null);
  readonly tutorLatencyMs = signal<number>(0);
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
    const demo = findLocalLibrasDemo(phrase, 'LIBRAS-BR');
    if (demo) {
      this.selectedConceptId.set(demo.featuredTutorConceptId);
      this.studentLandmarks.set([]);
      this.tutorEvaluation.set(null);
      this.tutorLatencyMs.set(0);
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
    this.applyPlaybackOptions(video);
    if (moveFocus) video.focus();
    void video.play().catch(() => {
      // A rejected autoplay attempt is not a file error; leave manual controls usable.
      if (video.error) this.onDemoVideoError();
    });
  }

  toggleDemoPlayback(): void {
    const video = this.demoVideoRef()?.nativeElement;
    if (!video || this.hasDemoVideoError()) return;
    if (!video.paused) {
      video.pause();
    } else {
      void video.play().catch(() => {
        if (video.error) this.onDemoVideoError();
      });
    }
  }

  toggleDemoSpeed(): void {
    this.demoSlow.update((value) => !value);
    this.applyPlaybackOptions();
  }

  toggleDemoCaptions(): void {
    this.demoCaptions.update((value) => !value);
    this.applyPlaybackOptions();
  }

  applyPlaybackOptions(video = this.demoVideoRef()?.nativeElement): void {
    if (!video) return;
    video.playbackRate = this.demoSlow() ? 0.5 : 1;
    const captions = video.textTracks[0];
    if (captions) captions.mode = this.demoCaptions() ? 'showing' : 'hidden';
  }

  onDemoVideoError(): void {
    this.demoPlaying.set(false);
    this.hasDemoVideoError.set(true);
  }

  selectTutorConcept(conceptId: string, scrollIntoView = false): void {
    this.selectedConceptId.set(conceptId);
    this.studentLandmarks.set([]);
    this.tutorEvaluation.set(null);
    this.tutorLatencyMs.set(0);

    if (scrollIntoView) {
      this.tutorSectionRef()?.nativeElement?.scrollIntoView({ behavior: 'smooth', block: 'start' });
    }
  }

  runSimulatedCorrection(): void {
    const t0 = typeof performance !== 'undefined' ? performance.now() : 0;
    const ref = this.referenceLandmarks();
    const displaced = displaceIndexFinger(ref, 65);
    const result = evaluateTutorPoseLocally({
      conceptId: this.selectedConceptId(),
      studentHandWorldLandmarks: displaced,
      isLeftHand: false,
      mirrorTargetForLeftHanded: false,
      locale: 'LIBRAS-BR',
    });

    this.studentLandmarks.set(displaced);
    this.tutorEvaluation.set(result);
    this.tutorLatencyMs.set(
      Number(
        Math.max(0.2, (typeof performance !== 'undefined' ? performance.now() : 0) - t0).toFixed(1),
      ),
    );
  }

  runAlignedPose(): void {
    const t0 = typeof performance !== 'undefined' ? performance.now() : 0;
    const ref = this.referenceLandmarks();
    const result = evaluateTutorPoseLocally({
      conceptId: this.selectedConceptId(),
      studentHandWorldLandmarks: ref,
      isLeftHand: false,
      mirrorTargetForLeftHanded: false,
      locale: 'LIBRAS-BR',
    });

    this.studentLandmarks.set(ref);
    this.tutorEvaluation.set(result);
    this.tutorLatencyMs.set(
      Number(
        Math.max(0.2, (typeof performance !== 'undefined' ? performance.now() : 0) - t0).toFixed(1),
      ),
    );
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
