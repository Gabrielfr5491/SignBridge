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
import { displaceIndexFinger, TutorEvaluateResponse } from '../training/training.contracts';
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
  imports: [TutorHandOverlayComponent],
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

  readonly selectedPhrase = signal<string>(FEATURED_DEMO_PHRASE);
  readonly isVideoPlayingVisible = signal(false);
  readonly hasDemoVideoError = signal(false);

  readonly activeDemo = computed(
    () =>
      findLocalLibrasDemo(this.selectedPhrase(), 'LIBRAS-BR') ??
      findLocalLibrasDemo(FEATURED_DEMO_PHRASE, 'LIBRAS-BR')!,
  );

  readonly selectedConceptId = signal<string>('GREETING_HELLO');
  readonly activeLesson = computed(
    () => findTutorLesson(this.selectedConceptId()) ?? TUTOR_REVIEWED_LESSONS[0],
  );

  readonly referenceLandmarks = computed<readonly number[]>(() =>
    getLocalReferenceHandMediaPipe(this.selectedConceptId(), false, 'LIBRAS-BR'),
  );
  readonly studentLandmarks = signal<readonly number[]>([]);
  readonly tutorEvaluation = signal<TutorEvaluateResponse | null>(null);
  readonly tutorLatencyMs = signal<number>(0);
  readonly isApiOffline = computed(() => this.shellStatus.apiHealth() === 'offline');

  selectDemoPhrase(phrase: string): void {
    this.selectedPhrase.set(phrase);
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
    if (moveFocus) video.focus({ preventScroll: true });
    void video.play().catch(() => {
      // A rejected autoplay attempt is not a file error; leave manual controls usable.
      if (video.error) this.onDemoVideoError();
    });
  }

  onDemoVideoError(): void {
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
