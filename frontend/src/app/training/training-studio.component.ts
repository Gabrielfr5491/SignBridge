import { LessonNavComponent } from './lesson-nav.component';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import { NgTemplateOutlet } from '@angular/common';
import {
  afterNextRender,
  Injector,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  InjectionToken,
  OnDestroy,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { Router } from '@angular/router';
import { buildAbsoluteClipUrl } from '../avatar/animation-queue.controller';
import { FeatureGuideComponent } from '../guides/feature-guide.component';
import { AvatarViewerComponent } from '../avatar/avatar-viewer.component';
import { resolveSignBridgeApiBaseUrl } from '../config/api-base-url';
import { ShellStatusService } from '../config/shell-status.service';
import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import {
  displaceIndexFinger,
  TrainingConceptOption,
  TrainingFrameInput,
  TrainingSampleSummary,
  TrainingSampleUploadRequest,
  TutorEvaluateResponse,
} from './training.contracts';
import { TrainingStudioService } from './training-studio.service';
import { StudioPersonalModel } from './studio-personal-model';
import { TutorHandOverlayComponent } from './tutor-hand-overlay.component';
import { findTutorLesson, TUTOR_REVIEWED_LESSONS } from './tutor-lessons.catalog';
import { evaluateTutorPoseLocally, getLocalReferenceHandMediaPipe } from './tutor-local-evaluator';
import {
  findTutorStudyPath,
  restoreStudyPaths,
  StudyPathProgress,
  studyPathDemo,
  TUTOR_STUDY_PATHS,
} from './tutor-study-paths';

export interface TrainingTimingOptions {
  countdownStepMs: number;
  recordingDurationMs: number;
}

export const TRAINING_TIMING_OPTIONS = new InjectionToken<TrainingTimingOptions>(
  'TRAINING_TIMING_OPTIONS',
  {
    providedIn: 'root',
    factory: () => ({
      countdownStepMs: 200,
      recordingDurationMs: 3000,
    }),
  },
);

@Component({
  selector: 'sb-training-studio',
  standalone: true,
  imports: [
    LessonNavComponent,
    WorkspaceHeadingComponent,
    NgTemplateOutlet,
    FeatureGuideComponent,
    AvatarViewerComponent,
    TutorHandOverlayComponent,
  ],
  templateUrl: './training-studio.component.html',
  styleUrl: './training-studio.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TrainingStudioComponent implements OnInit, OnDestroy {
  private readonly router = inject(Router, { optional: true });
  private readonly studioService = inject(TrainingStudioService);
  private readonly captureService = inject(HolisticCaptureService);
  private readonly shellStatus = inject(ShellStatusService);
  private readonly timingOptions = inject(TRAINING_TIMING_OPTIONS);
  private readonly avatarViewer = viewChild(AvatarViewerComponent);
  private readonly studioVideoRef = viewChild<ElementRef<HTMLVideoElement>>('studioVideo');

  private readonly captureSession = this.captureService.createSession();

  readonly apiBaseUrl = signal(this.resolveApiBaseUrl());
  readonly activeTab = signal<'record' | 'tutor'>('tutor');
  readonly personalModel = inject(StudioPersonalModel);
  readonly personalPhraseMode = signal(false);
  readonly personalPhrase = signal('');
  readonly personalMessage = signal('');
  readonly pendingPersonalLabel = signal('');
  readonly pendingUsedLocally = signal(false);
  readonly savePersonalConsent = signal(false);

  openPersonalTranslator(event: Event): void {
    if (!this.personalModel.ready() || !this.router) return;
    event.preventDefault();
    void this.router.navigate(['/translator'], {
      queryParams: { mode: 'sign-to-text', personal: '1' },
    });
  }

  setPersonalPhraseMode(value: boolean): void {
    if (this.isRecording() || this.pendingSample() || this.isUploading()) return;
    this.personalPhraseMode.set(value);
    if (value) this.selectedLocale.set('LIBRAS-BR');
  }

  trainWithCapture(): void {
    const sample = this.pendingSample();
    if (!sample || this.pendingUsedLocally() || sample.locale !== 'LIBRAS-BR') return;
    const result = this.personalModel.capture(this.pendingPersonalLabel(), sample.frames);
    this.personalMessage.set(result.message);
    // A held-out test must be a newly recorded capture, even after failure.
    this.pendingUsedLocally.set(true);
  }

  exportLocalTrainingSample(): void {
    const sample = this.pendingSample();
    if (
      !sample ||
      this.personalPhraseMode() ||
      !this.consentAccepted() ||
      sample.frames.some((frame) => frame.poseWorldLandmarks.length !== 99)
    ) {
      this.personalMessage.set(
        'Amostra incompleta. Grave com o tronco e as mãos no quadro para exportar.',
      );
      return;
    }
    // Dataset miner accepts this existing consented landmarks-only schema.
    // The export stays with the participant and is never sent by this action.
    const payload = { ...sample, signerId: sample.participantId, landmarksOnly: true };
    const url = URL.createObjectURL(
      new Blob([JSON.stringify(payload)], { type: 'application/json' }),
    );
    const link = document.createElement('a');
    link.href = url;
    link.download = 'signbridge-amostra-' + crypto.randomUUID() + '.json';
    link.click();
    setTimeout(() => URL.revokeObjectURL(url), 0);
    this.personalMessage.set(
      'Amostra exportada. Guarde o arquivo em local privado para o treinamento geral.',
    );
  }

  beginPersonalValidation(): void {
    if (this.personalModel.beginValidation())
      this.personalMessage.set(
        'Grave uma nova captura de cada item. Estes testes não entram no treino.',
      );
  }

  savePersonalTraining(): void {
    if (!this.savePersonalConsent()) return;
    this.personalMessage.set(
      this.personalModel.saveLocally()
        ? 'Treino salvo neste navegador. Você pode apagá-lo aqui.'
        : 'Não foi possível salvar; o treino continua apenas nesta sessão.',
    );
    this.savePersonalConsent.set(false);
  }

  clearPersonalTraining(): void {
    this.personalModel.clear();
    this.savePersonalConsent.set(false);
    this.personalMessage.set('Treino pessoal apagado deste dispositivo.');
  }

  reopenPersonalTraining(): void {
    this.personalModel.reopen();
    this.personalMessage.set(
      'Conferência reiniciada. Grave novamente os testes após ajustar o treino.',
    );
  }

  readonly fromPhrase = signal<string | null>(null);
  readonly participantId = signal('');
  readonly consentChecked = signal(false);
  readonly consentAccepted = signal(false);
  readonly consentStatus = signal('Nenhuma autorização ativa. Praticar não exige contribuir.');

  readonly concepts = signal<readonly TrainingConceptOption[]>([
    {
      conceptId: 'VERB_HELP',
      category: 'DirectionalVerb',
      librasGloss: 'AJUDAR',
      aslGloss: 'HELP',
    },
    { conceptId: 'VERB_WANT', category: 'CorePhrase', librasGloss: 'QUERER', aslGloss: 'WANT' },
    { conceptId: 'NOUN_WATER', category: 'CorePhrase', librasGloss: 'ÁGUA', aslGloss: 'WATER' },
    { conceptId: 'GREETING_HELLO', category: 'Greeting', librasGloss: 'OLÁ', aslGloss: 'HELLO' },
    {
      conceptId: 'COURTESY_THANK_YOU',
      category: 'Courtesy',
      librasGloss: 'OBRIGADO',
      aslGloss: 'THANK_YOU',
    },
  ]);
  readonly locales = signal<readonly string[]>(['LIBRAS-BR', 'LIBRAS-BA', 'LIBRAS-SP', 'ASL-US']);
  readonly selectedConceptId = signal('VERB_HELP');
  readonly selectedLocale = signal('LIBRAS-BR');
  readonly tutorLocale = signal('LIBRAS-BR');
  readonly reviewedLessons = TUTOR_REVIEWED_LESSONS;
  readonly activeLesson = computed(() =>
    this.tutorLocale() === 'LIBRAS-BR' ? findTutorLesson(this.selectedConceptId()) : null,
  );
  readonly tutorSearch = signal('');
  readonly filteredConcepts = computed(() => {
    const tokens = this.searchKey(this.tutorSearch()).split(' ').filter(Boolean);
    const concepts = new Map(this.concepts().map((concept) => [concept.conceptId, concept]));
    for (const lesson of this.reviewedLessons) {
      if (!concepts.has(lesson.conceptId))
        concepts.set(lesson.conceptId, {
          conceptId: lesson.conceptId,
          category: 'Tutor',
          librasGloss: lesson.title,
          aslGloss: '',
        });
    }
    return [...concepts.values()].filter((concept) => {
      const searchable = this.searchKey(this.conceptLabel(concept) + ' ' + concept.conceptId);
      return tokens.every((token) => searchable.includes(token));
    });
  });
  readonly referenceProvenance = computed(() =>
    this.activeLesson()
      ? 'Material introdutório em Libras (Brasil). Revisão linguística independente não confirmada.'
      : this.localeLabel(this.tutorLocale()) +
        ': não há material revisado para este sinal. Nenhuma demonstração de outra língua ou variante é usada como substituta.',
  );
  readonly savedLessons = signal<readonly string[]>([]);
  readonly resumeLesson = signal<string | null>(null);
  readonly progressStatus = signal('');
  readonly studyPaths = TUTOR_STUDY_PATHS;
  readonly activeStudyPathId = signal<string | null>(null);
  readonly resumeStudyPathId = signal<string | null>(null);
  readonly studyPathsProgress = signal<readonly StudyPathProgress[]>([]);
  readonly studyVideoFailed = signal(false);
  readonly activeStudyPath = computed(() => findTutorStudyPath(this.activeStudyPathId()));
  readonly activeStudyDemo = computed(() => {
    const path = this.activeStudyPath();
    return path ? studyPathDemo(path) : null;
  });
  readonly activeStudyProgress = computed(
    () =>
      this.studyPathsProgress().find(({ pathId }) => pathId === this.activeStudyPathId()) ?? null,
  );
  readonly studyStepIndex = computed(
    () =>
      this.activeStudyPath()?.steps.findIndex(
        ({ conceptId }) => conceptId === this.activeStudyProgress()?.stepId,
      ) ?? -1,
  );
  readonly activeStudyStep = computed(
    () => this.activeStudyPath()?.steps[this.studyStepIndex()] ?? null,
  );
  readonly studyGoalsRemaining = computed(() => {
    const state = this.activeStudyProgress();
    return (
      this.activeStudyPath()?.steps.filter(
        ({ conceptId }) => !state?.practiced.includes(conceptId),
      ) ?? []
    );
  });

  readonly pendingSample = signal<TrainingSampleUploadRequest | null>(null);
  readonly deleteCandidate = signal<string | null>(null);
  readonly isDeleting = signal(false);
  readonly videoFailed = signal(false);
  readonly tutorMediaReady = signal(false);
  readonly tutorVideoLoop = signal(false);

  updateTutorSeekability(video: HTMLVideoElement): void {
    this.tutorMediaReady.set(
      Number.isFinite(video.duration) && video.seekable.length > 0 && video.seekable.end(0) > 0,
    );
  }

  jumpTutorVideo(video: HTMLVideoElement, point: 'start' | 'middle' | 'end'): void {
    if (!this.tutorMediaReady() || !Number.isFinite(video.duration)) return;
    video.pause();
    const end = Math.max(0, video.duration - 0.05);
    video.currentTime = point === 'start' ? 0 : point === 'middle' ? end / 2 : end;
  }

  stepTutorVideo(video: HTMLVideoElement, deltaSeconds: number): void {
    if (!this.tutorMediaReady() || !Number.isFinite(video.duration)) return;
    video.pause();
    video.currentTime = Math.max(0, Math.min(video.duration, video.currentTime + deltaSeconds));
  }
  readonly selectedConceptInSearch = computed(() =>
    this.filteredConcepts().some((item) => item.conceptId === this.selectedConceptId()),
  );
  readonly participantValid = computed(() =>
    /^[A-Za-z0-9_-]{1,64}$/.test(this.participantId().trim()),
  );
  readonly captureStartPending = signal(false);
  readonly cameraHand = signal<'esquerda' | 'direita' | null>(null);

  readonly isCameraActive = this.captureSession.isStreaming;
  readonly cameraWorkerStatus = this.captureSession.workerStatus;
  readonly cameraStatusLabel = signal('Câmera desligada');
  readonly countdownLabel = signal('Pronto para capturar (3 s)');
  readonly isRecording = signal(false);
  readonly isUploading = signal(false);
  readonly recordedSamples = signal<readonly TrainingSampleSummary[]>([]);
  readonly studioPlayedCount = signal(0);
  readonly studioActiveClip = signal('Aguardando gravação');
  readonly studioError = signal<string | null>(null);
  readonly deleteStatus = signal<string | null>(null);

  readonly isLeftHanded = signal(false);
  readonly referenceLandmarks = signal<readonly number[]>(
    getLocalReferenceHandMediaPipe('VERB_HELP', false, 'LIBRAS-BR'),
  );
  readonly studentLandmarks = signal<readonly number[]>([]);
  readonly tutorEvaluation = signal<TutorEvaluateResponse | null>(null);
  readonly tutorLatencyMs = signal(0);
  readonly handLostInCamera = signal(false);
  readonly isSimulatedAttempt = signal(false);

  private readonly pendingTimers = new Set<number>();
  private readonly capturedStudioFrames: TrainingFrameInput[] = [];
  private isCapturingRecordingFrames = false;
  private lastTutorEvalAtMs = 0;
  private recordingGeneration = 0;
  private cameraGeneration = 0;
  private readonly progressKey = 'signbridge-tutor-progress-v1';
  private destroyed = false;
  private readonly sessionId = `studio-${Math.random().toString(36).slice(2, 10)}`;

  ngOnInit(): void {
    const params =
      typeof window !== 'undefined' ? new URLSearchParams(window.location.search) : null;
    const tabParam = params?.get('tab');
    const conceptParam = params?.get('concept');
    const localeParam = params?.get('locale');
    const fromPhraseParam = params?.get('fromPhrase');
    const demoCorrectionParam = params?.get('demoCorrection');

    this.restoreProgress();
    if (conceptParam && /^[A-Z][A-Z0-9_]{1,80}$/i.test(conceptParam)) {
      this.selectedConceptId.set(conceptParam.toUpperCase());
    }
    if (
      localeParam === 'LIBRAS-BR' ||
      localeParam === 'LIBRAS-BA' ||
      localeParam === 'LIBRAS-SP' ||
      localeParam === 'ASL-US'
    ) {
      this.selectedLocale.set(localeParam);
      this.tutorLocale.set(localeParam);
    }
    if (fromPhraseParam) {
      this.fromPhrase.set(fromPhraseParam);
    }
    if (tabParam === 'record' && !conceptParam && demoCorrectionParam !== '1') {
      this.activeTab.set('record');
    }

    this.applyLocalTutorReference();
    if (demoCorrectionParam === '1') {
      void this.showCorrectionExample();
    }
    void this.loadCatalogAndReference();
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    this.cameraGeneration++;
    this.recordingGeneration++;
    this.pendingSample.set(null);
    this.isCapturingRecordingFrames = false;
    this.captureSession.stop(true);
    for (const id of this.pendingTimers) {
      window.clearTimeout(id);
    }
    this.pendingTimers.clear();
  }

  backToTranslator(): void {
    if (!this.router) {
      return;
    }
    const params =
      typeof window !== 'undefined'
        ? new URLSearchParams(window.location.search)
        : new URLSearchParams();
    const queryParams: Record<string, string> = {};
    const phrase = this.fromPhrase();
    if (phrase) {
      if (this.shellStatus.apiHealth() === 'offline') {
        queryParams['demoPhrase'] = phrase;
      } else {
        queryParams['phrase'] = phrase;
      }
    }
    const apiParam = params.get('api');
    if (apiParam) {
      queryParams['api'] = apiParam;
    }
    const webglParam = params.get('webgl');
    if (webglParam) {
      queryParams['webgl'] = webglParam;
    }
    void this.router.navigate(['/translator'], { queryParams });
  }

  private readonly injector = inject(Injector);
  readonly expandCatalog = window.innerWidth > 640;
  readonly currentPhase = signal(0);

  goToPhase(index: number) {
    const target = document.getElementById('lesson-' + index);
    if (!target || this.activeTab() !== 'tutor') return;
    this.currentPhase.set(index);
    target.focus({ preventScroll: true });
    target.scrollIntoView?.({ block: 'start', behavior: 'instant' });
  }

  selectLesson(conceptId: string, fromStudyPath = false): void {
    if (!fromStudyPath) this.activeStudyPathId.set(null);
    this.selectedConceptId.set(conceptId);
    if (this.activeTab() === 'tutor') {
      this.currentPhase.set(1);
      afterNextRender(
        () => {
          const target = document.getElementById('lesson-1');
          const bounds = target?.getBoundingClientRect();
          if (bounds && (bounds.top < 0 || bounds.top + 360 > window.innerHeight))
            this.goToPhase(1);
        },
        { injector: this.injector },
      );
    }
    this.videoFailed.set(false);
    this.tutorMediaReady.set(false);
    this.tutorVideoLoop.set(false);
    this.resetAttempt();
    this.applyLocalTutorReference();
  }

  private resetAttempt(): void {
    this.studentLandmarks.set([]);
    this.tutorEvaluation.set(null);
    this.handLostInCamera.set(false);
    this.isSimulatedAttempt.set(false);
    this.cameraHand.set(null);
  }

  private searchKey(value: string): string {
    return value
      .normalize('NFD')
      .replace(/[\u0300-\u036f]/g, '')
      .replace(/_/g, ' ')
      .toLowerCase()
      .trim();
  }

  conceptLabel(concept: TrainingConceptOption): string {
    if (this.tutorLocale() === 'ASL-US') {
      return (
        (concept.aslGloss === concept.conceptId ? '' : concept.aslGloss).replace(/_/g, ' ') ||
        concept.librasGloss.replace(/_/g, ' ')
      );
    }
    const glossary: Readonly<Record<string, string>> = {
      AGUA: 'ÁGUA',
      OLA: 'OLÁ',
      VOCE: 'VOCÊ',
      CABECA: 'CABEÇA',
      TORAX: 'TÓRAX',
      ABDOMEN: 'ABDÔMEN',
      MEDICO: 'MÉDICO',
      EMERGENCIA: 'EMERGÊNCIA',
      NAO: 'NÃO',
      FAMILIA: 'FAMÍLIA',
      MAE: 'MÃE',
      IRMAO: 'IRMÃO',
      ONIBUS: 'ÔNIBUS',
      CAFE: 'CAFÉ',
      BANHEIRO: 'BANHEIRO',
      MANHA: 'MANHÃ',
      UNIVERSITARIO: 'UNIVERSITÁRIO',
    };
    return (
      findTutorLesson(concept.conceptId)?.title ??
      (glossary[concept.librasGloss.toUpperCase()] || concept.librasGloss.replace(/_/g, ' '))
    );
  }

  readonly selectedLessonTitle = computed(() => {
    const concept =
      this.filteredConcepts().find((item) => item.conceptId === this.selectedConceptId()) ??
      this.concepts().find((item) => item.conceptId === this.selectedConceptId());
    return concept
      ? this.conceptLabel(concept)
      : (this.activeLesson()?.title ?? 'Sinal indisponível');
  });

  localeLabel(locale: string): string {
    return (
      (
        {
          'LIBRAS-BR': 'Libras · Brasil',
          'LIBRAS-BA': 'Libras · Bahia (variante)',
          'LIBRAS-SP': 'Libras · São Paulo (variante)',
          'ASL-US': 'ASL · Estados Unidos',
        } as Record<string, string>
      )[locale] ?? locale
    );
  }

  onSearch(event: Event): void {
    this.tutorSearch.set((event.target as HTMLInputElement).value);
  }

  rememberLesson(): void {
    const lesson = this.activeLesson();
    if (!lesson) return;
    const existing = this.savedLessons();
    this.savedLessons.set(
      existing.includes(lesson.conceptId)
        ? existing.filter((id) => id !== lesson.conceptId)
        : [...existing, lesson.conceptId],
    );
    this.resumeLesson.set(lesson.conceptId);
    this.persistProgress(
      this.savedLessons().includes(lesson.conceptId)
        ? 'Sinal salvo para revisão neste navegador.'
        : 'Sinal removido da lista de revisão.',
    );
  }

  startStudyPath(id: string): void {
    const path = findTutorStudyPath(id);
    if (!path) return;
    this.stopCamera();
    this.tutorLocale.set('LIBRAS-BR');
    this.tutorSearch.set('');
    this.activeStudyPathId.set(id);
    this.resumeStudyPathId.set(id);
    this.studyVideoFailed.set(false);
    const state = this.activeStudyProgress() ?? {
      pathId: id,
      stepId: path.steps[0].conceptId,
      practiced: [],
    };
    this.updateStudyProgress(state);
    this.selectLesson(state.stepId, true);
    this.persistProgress('Percurso aberto neste navegador.');
  }

  changeStudyStep(offset: -1 | 1): void {
    const step = this.activeStudyPath()?.steps[this.studyStepIndex() + offset];
    const state = this.activeStudyProgress();
    if (!step || !state) return;
    this.updateStudyProgress({ ...state, stepId: step.conceptId });
    this.selectLesson(step.conceptId, true);
    this.persistProgress('Etapa selecionada.');
  }

  markStudyStep(): void {
    const state = this.activeStudyProgress();
    if (!state || state.practiced.includes(state.stepId)) return;
    this.updateStudyProgress({ ...state, practiced: [...state.practiced, state.stepId] });
    this.persistProgress(
      this.studyGoalsRemaining().length
        ? 'Etapa marcada para seu histórico.'
        : 'Percurso concluído. Revise os aspectos não avaliados no resumo.',
    );
  }

  studyPathTitle(id: string): string {
    return findTutorStudyPath(id)?.title ?? '';
  }

  private updateStudyProgress(state: StudyPathProgress): void {
    this.studyPathsProgress.update((items) => [
      ...items.filter(({ pathId }) => pathId !== state.pathId),
      state,
    ]);
  }

  private persistProgress(message: string): void {
    try {
      window.localStorage.setItem(
        this.progressKey,
        JSON.stringify({
          saved: this.savedLessons(),
          resume: this.resumeLesson(),
          lastPath: this.resumeStudyPathId(),
          paths: this.studyPathsProgress(),
        }),
      );
      this.progressStatus.set(message);
    } catch {
      this.progressStatus.set('Não foi possível guardar o progresso neste navegador.');
    }
  }

  clearProgress(): void {
    try {
      window.localStorage.removeItem(this.progressKey);
      this.savedLessons.set([]);
      this.resumeLesson.set(null);
      this.activeStudyPathId.set(null);
      this.resumeStudyPathId.set(null);
      this.studyPathsProgress.set([]);
      this.progressStatus.set('Progresso local apagado.');
    } catch {
      this.progressStatus.set('Não foi possível apagar o progresso neste navegador.');
    }
  }

  private restoreProgress(): void {
    try {
      const saved = JSON.parse(window.localStorage.getItem(this.progressKey) ?? 'null');
      this.studyPathsProgress.set(restoreStudyPaths(saved?.paths));
      if (
        typeof saved?.lastPath === 'string' &&
        this.studyPathsProgress().some(({ pathId }) => pathId === saved.lastPath)
      ) {
        this.resumeStudyPathId.set(saved.lastPath);
      }
      if (Array.isArray(saved?.saved)) {
        this.savedLessons.set(
          this.reviewedLessons
            .map((lesson) => lesson.conceptId)
            .filter((id) => saved.saved.includes(id)),
        );
      }
      if (typeof saved?.resume === 'string' && findTutorLesson(saved.resume))
        this.resumeLesson.set(saved.resume);
    } catch {
      /* Storage may be blocked or data may be invalid. */
    }
  }

  titleForLesson(conceptId: string): string {
    return findTutorLesson(conceptId)?.title ?? '';
  }

  resumeSavedLesson(conceptId: string): void {
    this.tutorSearch.set('');
    this.tutorLocale.set('LIBRAS-BR');
    this.selectLesson(conceptId);
  }

  onParticipantInput(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.participantId.set(input.value);
    this.consentAccepted.set(false);
    this.consentChecked.set(false);
    this.consentStatus.set('Confirme a autorização para este identificador.');
    this.recordedSamples.set([]);
    this.deleteCandidate.set(null);
    this.discardSample();
  }

  setTab(tab: 'record' | 'tutor'): void {
    if (tab === this.activeTab()) return;
    this.stopCamera();
    this.resetAttempt();
    this.activeTab.set(tab);
    this.studioError.set(null);
    if (tab === 'record' && typeof requestAnimationFrame === 'function') {
      requestAnimationFrame(() => this.avatarViewer()?.refreshLayout());
    }
  }

  onTabKey(event: KeyboardEvent, tab: 'record' | 'tutor'): void {
    if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault();
    const next =
      event.key === 'Home'
        ? 'tutor'
        : event.key === 'End'
          ? 'record'
          : tab === 'tutor'
            ? 'record'
            : 'tutor';
    this.setTab(next);
    document.getElementById('tab-studio-' + next)?.focus();
  }

  private stopCamera(): void {
    this.cameraGeneration++;
    this.recordingGeneration++;
    this.isCapturingRecordingFrames = false;
    if (this.isRecording()) {
      this.isRecording.set(false);
      this.capturedStudioFrames.length = 0;
      this.countdownLabel.set('Captura interrompida. Nada foi enviado.');
    }
    this.captureSession.stop(true);
    this.handLostInCamera.set(false);
    this.cameraStatusLabel.set('Câmera desligada');
  }

  async toggleLiveCamera(): Promise<void> {
    if (this.captureStartPending() || (!this.activeLesson() && this.activeTab() === 'tutor'))
      return;
    this.studioError.set(null);
    if (this.isCameraActive()) {
      this.stopCamera();
      this.resetAttempt();
      return;
    }
    const generation = ++this.cameraGeneration;
    this.captureStartPending.set(true);
    this.cameraStatusLabel.set('Iniciando câmera no navegador…');
    try {
      const started = await this.captureSession.start({
        videoElement: this.studioVideoRef()?.nativeElement ?? null,
        audio: false,
        sessionId: this.sessionId,
        getSourceLanguage: () =>
          this.activeTab() === 'tutor' ? this.tutorLocale() : this.selectedLocale(),
        getIsMirrored: () => true,
        onFrame: (payload) => this.handleLiveHolisticFrame(payload),
        onStatusChange: (status) => {
          if (generation === this.cameraGeneration) this.cameraStatusLabel.set(status);
        },
      });
      if (generation !== this.cameraGeneration || this.destroyed) {
        this.captureSession.stop(true);
        return;
      }
      if (!started)
        this.cameraStatusLabel.set('Câmera indisponível. Confira a permissão ou use a simulação.');
    } finally {
      this.captureStartPending.set(false);
    }
  }

  onConsentCheckboxChange(event: Event): void {
    const checkbox = event.target as HTMLInputElement;
    this.consentChecked.set(checkbox.checked);
    if (!checkbox.checked) {
      this.consentAccepted.set(false);
      this.discardSample();
      this.stopCamera();
      this.consentStatus.set('Autorização retirada. Nenhuma nova amostra será enviada.');
    }
  }

  async onAcceptConsent(): Promise<void> {
    this.studioError.set(null);
    this.deleteStatus.set(null);

    if (!this.consentChecked() || !this.participantValid() || this.activeTab() !== 'record') {
      this.studioError.set(
        'Informe um código válido e marque a autorização na aba de contribuição.',
      );
      return;
    }

    this.consentAccepted.set(true);
    this.consentStatus.set(
      'Autorização confirmada. Uma captura só será enviada se você escolher Enviar amostra.',
    );
    await this.refreshSamplesList();
  }

  onConceptChange(event: Event): void {
    this.selectLesson((event.target as HTMLSelectElement).value);
  }

  onLocaleChange(event: Event): void {
    this.selectedLocale.set((event.target as HTMLSelectElement).value);
  }

  onTutorLocaleChange(event: Event): void {
    this.stopCamera();
    this.tutorLocale.set((event.target as HTMLSelectElement).value);
    this.activeStudyPathId.set(null);
    this.videoFailed.set(false);
    this.tutorMediaReady.set(false);
    this.tutorVideoLoop.set(false);
    this.tutorSearch.set('');
    this.resetAttempt();
    this.applyLocalTutorReference();
  }

  async startRecording(): Promise<void> {
    if (
      !this.consentAccepted() ||
      !this.participantValid() ||
      !this.isCameraActive() ||
      this.activeTab() !== 'record' ||
      this.isRecording() ||
      this.isUploading() ||
      this.pendingSample()
    )
      return;
    const phraseMode = this.personalPhraseMode();
    const phrase = this.personalPhrase().trim();
    if (phraseMode && (!phrase || phrase.length > 80)) {
      this.studioError.set('Informe a frase em português antes de capturar.');
      return;
    }
    const conceptLabel = this.concepts().find(
      (item) => item.conceptId === this.selectedConceptId(),
    )?.librasGloss;
    const personalLabel = phraseMode ? phrase : (conceptLabel ?? '');
    const generation = ++this.recordingGeneration;
    const metadata = {
      participantId: this.participantId().trim(),
      conceptId: this.selectedConceptId(),
      locale: this.selectedLocale(),
      consentAccepted: true,
      consentVersion: 'lgpd-v1',
    };
    const valid = () =>
      !this.destroyed &&
      generation === this.recordingGeneration &&
      this.activeTab() === 'record' &&
      this.consentAccepted() &&
      this.isCameraActive();
    this.studioError.set(null);
    this.deleteStatus.set(null);
    this.isRecording.set(true);
    this.capturedStudioFrames.length = 0;
    try {
      for (const step of [3, 2, 1]) {
        this.countdownLabel.set(`Contagem regressiva: ${step}`);
        await this.sleep(this.timingOptions.countdownStepMs);
        if (!valid()) return;
      }
      this.isCapturingRecordingFrames = true;
      this.countdownLabel.set('Capturando pontos da câmera neste navegador…');
      await this.sleep(this.timingOptions.recordingDurationMs * (phraseMode ? 2 : 1));
      if (!valid()) return;
      const frames = this.capturedStudioFrames.splice(0);
      if (frames.length < 2) {
        this.countdownLabel.set(
          'Nenhum ponto suficiente detectado. Reenquadre as mãos e tente de novo. Nada foi enviado.',
        );
        return;
      }
      this.pendingSample.set({ ...metadata, frames });
      this.pendingPersonalLabel.set(personalLabel);
      this.pendingUsedLocally.set(false);
      this.countdownLabel.set('Captura pronta para revisão. Nada foi enviado.');
    } finally {
      if (generation === this.recordingGeneration) {
        this.isCapturingRecordingFrames = false;
        this.isRecording.set(false);
        this.capturedStudioFrames.length = 0;
      }
    }
  }

  discardSample(): void {
    if (this.pendingSample()) {
      this.pendingSample.set(null);
      this.pendingPersonalLabel.set('');
      this.pendingUsedLocally.set(false);
      this.countdownLabel.set('Captura descartada. Nada foi enviado.');
    }
  }

  async sendSample(): Promise<void> {
    const sample = this.pendingSample();
    if (
      !sample ||
      this.personalPhraseMode() ||
      !this.consentAccepted() ||
      this.activeTab() !== 'record' ||
      sample.participantId !== this.participantId().trim() ||
      this.isUploading()
    )
      return;
    this.isUploading.set(true);
    this.studioError.set(null);
    try {
      const created = await this.studioService.uploadSample(this.apiBaseUrl(), sample);
      if (this.destroyed) return;
      this.pendingSample.set(null);
      this.recordedSamples.update((current) => [created, ...current]);
      this.countdownLabel.set(`Amostra enviada e clipe gerado (${created.frameCount} quadros).`);
      this.playStudioClip(created.sampleId, created.conceptId, created.locale, created.clipUrl);
    } catch {
      this.studioError.set(
        'Não foi possível confirmar o envio. Confira a lista de amostras antes de reenviar.',
      );
      await this.refreshSamplesList();
    } finally {
      this.isUploading.set(false);
    }
  }

  playStudioClip(sampleId: string, conceptId: string, locale: string, clipUrl: string): void {
    this.studioPlayedCount.set(0);
    this.avatarViewer()?.playSequence([
      {
        id: sampleId,
        label: `${conceptId} (${locale})`,
        conceptId,
        clipUrl: buildAbsoluteClipUrl(this.apiBaseUrl(), clipUrl),
        isFingerspelling: false,
        letter: null,
        directionalVector: 'NONE',
        facialExpressionHint: null,
        crossFadeSeconds: 0.22,
      },
    ]);
  }

  requestDeleteParticipantData(): void {
    if (this.participantValid() && this.activeTab() === 'record' && !this.isDeleting())
      this.deleteCandidate.set(this.participantId().trim());
  }

  async deleteParticipantData(): Promise<void> {
    const pid = this.participantId().trim();
    if (
      !this.participantValid() ||
      this.activeTab() !== 'record' ||
      this.isDeleting() ||
      this.deleteCandidate() !== pid
    )
      return;
    this.deleteCandidate.set(null);
    this.isDeleting.set(true);
    this.studioError.set(null);
    try {
      const result = await this.studioService.deleteParticipantData(this.apiBaseUrl(), pid);
      this.recordedSamples.set([]);
      this.avatarViewer()?.stopSequence();
      this.studioPlayedCount.set(0);
      this.studioActiveClip.set('Dados excluídos');
      this.deleteStatus.set(
        `O servidor removeu ${result.deletedSamples} amostra(s) e ${result.deletedClips} clipe(s) de ${result.participantId}.`,
      );
    } catch {
      this.studioError.set(
        'Não foi possível confirmar a exclusão. Verifique o identificador e use a sessão original de contribuição.',
      );
    } finally {
      this.isDeleting.set(false);
    }
  }

  async onToggleLeftHanded(): Promise<void> {
    this.isLeftHanded.update((v) => !v);
    this.resetAttempt();
    this.applyLocalTutorReference();
  }

  async showCorrectionExample(): Promise<void> {
    this.studioError.set(null);
    this.handLostInCamera.set(false);
    this.isSimulatedAttempt.set(true);
    await this.evaluateStudentPose(displaceIndexFinger(this.referenceLandmarks(), 65), true);
  }

  async evaluateMatchedPose(): Promise<void> {
    this.studioError.set(null);
    this.handLostInCamera.set(false);
    this.isSimulatedAttempt.set(true);
    await this.evaluateStudentPose(this.referenceLandmarks(), true);
  }

  async evaluateAmberPose(): Promise<void> {
    this.studioError.set(null);
    this.handLostInCamera.set(false);
    this.isSimulatedAttempt.set(true);
    await this.evaluateStudentPose(displaceIndexFinger(this.referenceLandmarks(), 25), true);
  }

  async evaluateDisplacedIndexPose(): Promise<void> {
    await this.showCorrectionExample();
  }

  simulateHandLost(): void {
    this.handLostInCamera.set(true);
    this.isSimulatedAttempt.set(true);
    this.studentLandmarks.set([]);
    this.tutorEvaluation.set(null);
  }

  onStudioActiveClipChanged(label: string | null): void {
    this.studioActiveClip.set(label ?? 'Pré-visualização concluída');
  }

  onStudioPlayedCountChanged(count: number): void {
    this.studioPlayedCount.set(count);
  }

  async loadCatalogAndReference(): Promise<void> {
    this.applyLocalTutorReference();
    if (this.shellStatus.apiHealth() === 'offline') {
      return;
    }

    try {
      const catalog = await this.studioService.getCatalog(this.apiBaseUrl());
      if (catalog.concepts.length > 0) {
        this.concepts.set(catalog.concepts);
      }
      if (catalog.locales.length > 0) {
        this.locales.set(catalog.locales);
      }
    } catch {
      // Retain default MVP fallback concepts when API is temporarily offline.
    }
  }

  private handleLiveHolisticFrame(payload: HolisticFramePayload): void {
    const hasPoseOrHands =
      payload.poseWorldLandmarks.length >= 17 * 3 ||
      payload.leftHandWorldLandmarks.length >= 63 ||
      payload.rightHandWorldLandmarks.length >= 63;

    if (
      this.isCapturingRecordingFrames &&
      hasPoseOrHands &&
      this.capturedStudioFrames.length < 300
    ) {
      this.capturedStudioFrames.push({
        timestampMs: payload.timestampMs,
        poseWorldLandmarks: [...payload.poseWorldLandmarks],
        leftHandWorldLandmarks: [...payload.leftHandWorldLandmarks],
        rightHandWorldLandmarks: [...payload.rightHandWorldLandmarks],
        faceBlendshapes: [...payload.faceBlendshapes],
      });
    }

    if (this.activeTab() === 'tutor' && this.activeLesson()) {
      const now = performance.now();
      if (now - this.lastTutorEvalAtMs < 250) {
        return;
      }

      const preferredHand = this.isLeftHanded()
        ? payload.leftHandWorldLandmarks
        : payload.rightHandWorldLandmarks;
      if (preferredHand.length >= 63) {
        this.handLostInCamera.set(false);
        this.cameraHand.set(this.isLeftHanded() ? 'esquerda' : 'direita');
        this.lastTutorEvalAtMs = now;
        this.evaluateStudentPose(preferredHand, false);
      } else {
        this.resetAttempt();
        this.handLostInCamera.set(true);
      }
    }
  }

  private async refreshSamplesList(): Promise<void> {
    const pid = this.participantId().trim();
    if (!this.participantValid()) return;

    try {
      const list = await this.studioService.listSamples(this.apiBaseUrl(), pid);
      if (pid === this.participantId().trim()) this.recordedSamples.set(list);
    } catch {
      // Non-fatal in offline preview
    }
  }

  private applyLocalTutorReference(): void {
    this.referenceLandmarks.set(
      this.activeLesson()
        ? getLocalReferenceHandMediaPipe(
            this.selectedConceptId(),
            this.isLeftHanded(),
            this.tutorLocale(),
          )
        : [],
    );
  }

  private evaluateStudentPose(landmarks63: readonly number[], isSimulated: boolean): void {
    if (landmarks63.length < 63 || !this.activeLesson()) return;
    const t0 = performance.now();
    const result = evaluateTutorPoseLocally({
      conceptId: this.selectedConceptId(),
      studentHandWorldLandmarks: landmarks63,
      isLeftHand: this.isLeftHanded(),
      mirrorTargetForLeftHanded: this.isLeftHanded(),
      locale: this.tutorLocale(),
    });
    this.isSimulatedAttempt.set(isSimulated);
    if (isSimulated) this.cameraHand.set(null);
    this.studentLandmarks.set(landmarks63);
    this.tutorEvaluation.set(result);
    this.tutorLatencyMs.set(Number((performance.now() - t0).toFixed(1)));
  }

  private sleep(ms: number): Promise<void> {
    return new Promise((resolve) => {
      const timerId = window.setTimeout(() => {
        this.pendingTimers.delete(timerId);
        resolve();
      }, ms);
      this.pendingTimers.add(timerId);
    });
  }

  private resolveApiBaseUrl(): string {
    return resolveSignBridgeApiBaseUrl();
  }
}
