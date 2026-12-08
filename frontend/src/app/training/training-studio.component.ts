import {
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
  buildSyntheticStudioFrames,
  displaceIndexFinger,
  TrainingConceptOption,
  TrainingFrameInput,
  TrainingSampleSummary,
  TutorEvaluateResponse,
} from './training.contracts';
import { TrainingStudioService } from './training-studio.service';
import { TutorHandOverlayComponent } from './tutor-hand-overlay.component';
import { findTutorLesson, TUTOR_REVIEWED_LESSONS } from './tutor-lessons.catalog';
import {
  describeLocalTutorProvenance,
  evaluateTutorPoseLocally,
  getLocalReferenceHandMediaPipe,
} from './tutor-local-evaluator';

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
  imports: [FeatureGuideComponent, AvatarViewerComponent, TutorHandOverlayComponent],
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
  readonly activeTab = signal<'record' | 'tutor'>('record');
  readonly fromPhrase = signal<string | null>(null);
  readonly participantId = signal('participante-01');
  readonly consentChecked = signal(false);
  readonly consentAccepted = signal(false);
  readonly consentStatus = signal('Consentimento pendente (somente landmarks são armazenados).');

  readonly concepts = signal<readonly TrainingConceptOption[]>([
    {
      conceptId: 'VERB_HELP',
      category: 'DirectionalVerb',
      librasGloss: 'AJUDAR',
      aslGloss: 'HELP',
    },
    { conceptId: 'VERB_WANT', category: 'CorePhrase', librasGloss: 'QUERER', aslGloss: 'WANT' },
    { conceptId: 'NOUN_WATER', category: 'CorePhrase', librasGloss: 'AGUA', aslGloss: 'WATER' },
    { conceptId: 'GREETING_HELLO', category: 'Greeting', librasGloss: 'OLA', aslGloss: 'HELLO' },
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
  readonly activeLesson = computed(() => findTutorLesson(this.selectedConceptId()));
  readonly referenceProvenance = signal(
    'Sinal revisado do piloto inicial (LIBRAS-BR · postura de mão).',
  );

  readonly isCameraActive = this.captureSession.isStreaming;
  readonly cameraWorkerStatus = this.captureSession.workerStatus;
  readonly cameraStatusLabel = signal('Câmera desligada (modo offline/simulado disponível)');
  readonly countdownLabel = signal('Pronto para gravar (3s)');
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
  private tutorEvalInFlight = false;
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

    if (conceptParam) {
      this.selectedConceptId.set(conceptParam.trim().toUpperCase());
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
    if (tabParam === 'tutor' || Boolean(conceptParam) || demoCorrectionParam === '1') {
      this.activeTab.set('tutor');
    }

    this.applyLocalTutorReference();
    if (demoCorrectionParam === '1') {
      void this.showCorrectionExample();
    }
    void this.loadCatalogAndReference();
  }

  ngOnDestroy(): void {
    this.destroyed = true;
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

  selectLesson(conceptId: string): void {
    this.selectedConceptId.set(conceptId);
    this.studentLandmarks.set([]);
    this.tutorEvaluation.set(null);
    this.handLostInCamera.set(false);
    this.isSimulatedAttempt.set(false);
    this.applyLocalTutorReference();
    void this.loadTutorReference();
  }

  onParticipantInput(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.participantId.set(input.value);
  }

  setTab(tab: 'record' | 'tutor'): void {
    this.activeTab.set(tab);
    if (tab === 'record' && typeof requestAnimationFrame === 'function') {
      requestAnimationFrame(() => this.avatarViewer()?.refreshLayout());
    }
  }

  async toggleLiveCamera(): Promise<void> {
    this.studioError.set(null);

    if (this.isCameraActive()) {
      this.isCapturingRecordingFrames = false;
      this.captureSession.stop(true);
      this.handLostInCamera.set(false);
      this.cameraStatusLabel.set('Câmera desligada');
      return;
    }

    this.cameraStatusLabel.set('Iniciando câmera e MediaPipe local...');
    const started = await this.captureSession.start({
      videoElement: this.studioVideoRef()?.nativeElement ?? null,
      audio: false,
      sessionId: this.sessionId,
      getSourceLanguage: () => this.selectedLocale(),
      getIsMirrored: () => true,
      onFrame: (payload) => this.handleLiveHolisticFrame(payload),
      onStatusChange: (status) => {
        this.cameraStatusLabel.set(`Câmera ativa · ${status}`);
      },
    });

    if (!started) {
      this.cameraStatusLabel.set(this.cameraWorkerStatus());
    }
  }

  onConsentCheckboxChange(event: Event): void {
    const checkbox = event.target as HTMLInputElement;
    this.consentChecked.set(checkbox.checked);
    if (!checkbox.checked) {
      this.consentAccepted.set(false);
      this.consentStatus.set('Consentimento revogado — gravação bloqueada.');
    }
  }

  async onAcceptConsent(): Promise<void> {
    this.studioError.set(null);
    this.deleteStatus.set(null);

    if (!this.consentChecked() || !this.participantId().trim()) {
      this.studioError.set('Informe o identificador do participante e marque a caixa LGPD.');
      return;
    }

    this.consentAccepted.set(true);
    this.consentStatus.set(
      `Consentimento LGPD ativo para '${this.participantId().trim()}' (somente landmarks).`,
    );
    await this.refreshSamplesList();
  }

  onConceptChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.selectedConceptId.set(select.value);
    this.studentLandmarks.set([]);
    this.tutorEvaluation.set(null);
    this.handLostInCamera.set(false);
    this.isSimulatedAttempt.set(false);
    this.applyLocalTutorReference();
    void this.loadTutorReference();
  }

  onLocaleChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.selectedLocale.set(select.value);
  }

  onTutorLocaleChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.tutorLocale.set(select.value);
    this.studentLandmarks.set([]);
    this.tutorEvaluation.set(null);
    this.isSimulatedAttempt.set(false);
    this.applyLocalTutorReference();
    void this.loadTutorReference();
  }

  async startRecording(): Promise<void> {
    if (!this.consentAccepted() || this.isRecording() || this.isUploading()) {
      return;
    }

    this.studioError.set(null);
    this.deleteStatus.set(null);
    this.isRecording.set(true);
    this.capturedStudioFrames.length = 0;

    try {
      for (const step of [3, 2, 1]) {
        this.countdownLabel.set(`Contagem regressiva: ${step}`);
        await this.sleep(this.timingOptions.countdownStepMs);
        if (this.destroyed) {
          return;
        }
      }

      this.isCapturingRecordingFrames = this.isCameraActive();
      this.countdownLabel.set(
        this.isCameraActive()
          ? 'Gravando landmarks reais da câmera (3s @ 30 FPS)...'
          : 'Gravando landmarks (3s @ 30 FPS)...',
      );
      await this.sleep(this.timingOptions.recordingDurationMs);
      this.isCapturingRecordingFrames = false;
      if (this.destroyed) {
        return;
      }

      this.isRecording.set(false);
      this.isUploading.set(true);
      this.countdownLabel.set('Gerando dataset e .glb validado...');

      const frames =
        this.capturedStudioFrames.length >= 2
          ? [...this.capturedStudioFrames]
          : buildSyntheticStudioFrames(90, this.referenceLandmarks());

      const created = await this.studioService.uploadSample(this.apiBaseUrl(), {
        participantId: this.participantId().trim(),
        conceptId: this.selectedConceptId(),
        locale: this.selectedLocale(),
        consentAccepted: true,
        consentVersion: 'lgpd-v1',
        frames,
      });

      this.recordedSamples.update((current) => [
        {
          sampleId: created.sampleId,
          participantId: created.participantId,
          conceptId: created.conceptId,
          locale: created.locale,
          frameCount: created.frameCount,
          durationSeconds: created.durationSeconds,
          clipUrl: created.clipUrl,
          recordedAtUtc: created.recordedAtUtc,
        },
        ...current,
      ]);

      this.countdownLabel.set(
        `Amostra salva (${created.frameCount} quadros) e clipe '${created.sampleId}.glb' validado!`,
      );
      this.playStudioClip(created.sampleId, created.conceptId, created.locale, created.clipUrl);
    } catch (err: unknown) {
      this.studioError.set(err instanceof Error ? err.message : String(err));
      this.countdownLabel.set('Erro na gravação.');
    } finally {
      this.isCapturingRecordingFrames = false;
      this.isRecording.set(false);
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

  async deleteParticipantData(): Promise<void> {
    const pid = this.participantId().trim();
    if (!pid) {
      return;
    }

    this.studioError.set(null);
    try {
      const result = await this.studioService.deleteParticipantData(this.apiBaseUrl(), pid);
      this.recordedSamples.set([]);
      this.avatarViewer()?.stopSequence();
      this.studioPlayedCount.set(0);
      this.studioActiveClip.set('Dados excluídos');
      this.deleteStatus.set(
        `Excluídos ${result.deletedSamples} registro(s) JSON e ${result.deletedClips} clipe(s) .glb de '${result.participantId}'.`,
      );
    } catch (err: unknown) {
      this.studioError.set(err instanceof Error ? err.message : String(err));
    }
  }

  async onToggleLeftHanded(): Promise<void> {
    this.isLeftHanded.update((v) => !v);
    this.studentLandmarks.set([]);
    this.tutorEvaluation.set(null);
    this.isSimulatedAttempt.set(false);
    this.applyLocalTutorReference();
    await this.loadTutorReference();
  }

  async showCorrectionExample(): Promise<void> {
    this.studioError.set(null);
    this.handLostInCamera.set(false);
    this.isSimulatedAttempt.set(true);
    await this.ensureReferenceLoaded();
    await this.evaluateStudentPose(displaceIndexFinger(this.referenceLandmarks(), 65), true);
  }

  async evaluateMatchedPose(): Promise<void> {
    this.studioError.set(null);
    this.handLostInCamera.set(false);
    this.isSimulatedAttempt.set(true);
    await this.ensureReferenceLoaded();
    await this.evaluateStudentPose(this.referenceLandmarks(), true);
  }

  async evaluateAmberPose(): Promise<void> {
    this.studioError.set(null);
    this.handLostInCamera.set(false);
    this.isSimulatedAttempt.set(true);
    await this.ensureReferenceLoaded();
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

    await this.loadTutorReference();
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

    if (this.activeTab() === 'tutor' && !this.tutorEvalInFlight) {
      const now = performance.now();
      if (now - this.lastTutorEvalAtMs < 250) {
        return;
      }

      const preferredHand = this.isLeftHanded()
        ? payload.leftHandWorldLandmarks.length >= 63
          ? payload.leftHandWorldLandmarks
          : payload.rightHandWorldLandmarks
        : payload.rightHandWorldLandmarks.length >= 63
          ? payload.rightHandWorldLandmarks
          : payload.leftHandWorldLandmarks;

      if (preferredHand.length >= 63) {
        this.handLostInCamera.set(false);
        this.isSimulatedAttempt.set(false);
        this.lastTutorEvalAtMs = now;
        void this.evaluateStudentPose(preferredHand, false);
      } else {
        this.handLostInCamera.set(true);
      }
    }
  }

  private async refreshSamplesList(): Promise<void> {
    const pid = this.participantId().trim();
    if (!pid) {
      return;
    }

    try {
      const list = await this.studioService.listSamples(this.apiBaseUrl(), pid);
      this.recordedSamples.set(list);
    } catch {
      // Non-fatal in offline preview
    }
  }

  private applyLocalTutorReference(): void {
    const localLandmarks = getLocalReferenceHandMediaPipe(
      this.selectedConceptId(),
      this.isLeftHanded(),
      this.tutorLocale(),
    );
    const provenance = describeLocalTutorProvenance(this.selectedConceptId(), this.tutorLocale());
    this.referenceLandmarks.set(localLandmarks);
    this.referenceProvenance.set(provenance.provenanceNote);
  }

  private async ensureReferenceLoaded(): Promise<void> {
    if (this.referenceLandmarks().length < 63) {
      this.applyLocalTutorReference();
      await this.loadTutorReference();
    }
  }

  private async loadTutorReference(): Promise<void> {
    this.applyLocalTutorReference();
    if (this.shellStatus.apiHealth() === 'offline') {
      return;
    }

    try {
      const ref = await this.studioService.getTutorReference(
        this.apiBaseUrl(),
        this.selectedConceptId(),
        this.isLeftHanded(),
        this.tutorLocale(),
      );
      this.referenceLandmarks.set(ref.handWorldLandmarks);
      if (ref.provenanceNote) {
        this.referenceProvenance.set(ref.provenanceNote);
      }
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      if (!reason.includes('(HTTP ')) {
        this.shellStatus.apiHealth.set('offline');
        this.studioError.set(null);
      } else {
        this.studioError.set(reason);
      }
    }
  }

  private async evaluateStudentPose(
    landmarks63: readonly number[],
    isSimulated = true,
  ): Promise<void> {
    if (landmarks63.length < 63) {
      return;
    }

    const requestPayload = {
      conceptId: this.selectedConceptId(),
      studentHandWorldLandmarks: landmarks63,
      isLeftHand: this.isLeftHanded(),
      mirrorTargetForLeftHanded: this.isLeftHanded(),
      locale: this.tutorLocale(),
    };

    if (this.shellStatus.apiHealth() === 'offline') {
      const t0 = performance.now();
      const localEval = evaluateTutorPoseLocally(requestPayload);
      this.isSimulatedAttempt.set(isSimulated);
      this.studentLandmarks.set(landmarks63);
      this.tutorEvaluation.set(localEval);
      if (localEval.provenanceNote) {
        this.referenceProvenance.set(localEval.provenanceNote);
      }
      this.tutorLatencyMs.set(Number((performance.now() - t0).toFixed(1)));
      this.studioError.set(null);
      return;
    }

    this.tutorEvalInFlight = true;
    const t0 = performance.now();
    try {
      const result = await this.studioService.evaluateTutorPose(this.apiBaseUrl(), requestPayload);

      this.isSimulatedAttempt.set(isSimulated);
      this.studentLandmarks.set(landmarks63);
      this.tutorEvaluation.set(result);
      if (result.provenanceNote) {
        this.referenceProvenance.set(result.provenanceNote);
      }
      this.tutorLatencyMs.set(Number((performance.now() - t0).toFixed(1)));
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      if (!reason.includes('(HTTP ')) {
        this.shellStatus.apiHealth.set('offline');
        const localEval = evaluateTutorPoseLocally(requestPayload);
        this.isSimulatedAttempt.set(isSimulated);
        this.studentLandmarks.set(landmarks63);
        this.tutorEvaluation.set(localEval);
        if (localEval.provenanceNote) {
          this.referenceProvenance.set(localEval.provenanceNote);
        }
        this.tutorLatencyMs.set(Number((performance.now() - t0).toFixed(1)));
        this.studioError.set(null);
      } else {
        this.studioError.set(reason);
      }
    } finally {
      this.tutorEvalInFlight = false;
    }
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
