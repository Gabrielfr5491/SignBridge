import { WorkspaceHeadingComponent } from '../workspace-heading';
import {
  afterNextRender,
  Injector,
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  OnDestroy,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { Router } from '@angular/router';
import {
  expandPlaybackItemsToQueue,
  normalizeAsciiUpperLetters,
} from '../avatar/animation-queue.controller';
import { AvatarStageState, AvatarViewerComponent } from '../avatar/avatar-viewer.component';
import { resolveSignBridgeApiBaseUrl } from '../config/api-base-url';
import { isRenderApi, readApiJson } from '../config/api-readiness';
import { ShellStatusService } from '../config/shell-status.service';
import {
  HandImageLandmarks,
  HolisticFramePayload,
  UnifiedTranslationResult,
} from '../contracts/holistic.contracts';
import { Teaching } from '../recording/teaching.service';
import { StudioPersonalModel } from '../training/studio-personal-model';
import { TurnDetector, atRest } from '../atendimento/turn-detector';
import { phraseFrame } from '../atendimento/personal-model';
import { computePercentile } from '../telemetry/telemetry.utils';
import { findTutorLesson, TUTOR_REVIEWED_LESSONS } from '../training/tutor-lessons.catalog';
import { SignHubService } from '../transport/sign-hub.service';
import { CameraRecognitionStatusUpdate } from '../transport/sign-reading';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import { clearHandOverlay, drawHandOverlay } from '../vision/hand-preview';
import {
  GlossToSentenceToken,
  Via1SourceSignLocale,
  Via1TargetSpokenLanguage,
} from './gloss-to-sentence.contracts';
import {
  AVAILABLE_VIDEO_DEMO_PHRASES,
  FEATURED_DEMO_PHRASE,
  findLocalLibrasDemo,
  resolveReviewedLibrasVideo,
  SITUATION_PHRASE_GROUPS,
  SituationId,
} from './libras-demo-catalog';
import { ReadingCreditsComponent } from './reading-credits.component';
import { SpeechRecognitionService } from './speech-recognition.service';
import {
  AmbiguityPrompt,
  PhraseCoverageStatus,
  TextToSignPlaybackItem,
  Via2SourceLanguage,
  Via2TargetSignLocale,
} from './text-to-sign.contracts';
import { SIGNBRIDGE_FETCH_FN, TextToSignService } from './text-to-sign.service';
import { FeatureGuideComponent } from '../guides/feature-guide.component';
import { Via1PanelComponent } from './via1-panel.component';

export type TranslatorMode = 'text-to-sign' | 'sign-to-text';

@Component({
  selector: 'sb-translator-page',
  standalone: true,
  imports: [
    WorkspaceHeadingComponent,
    FeatureGuideComponent,
    AvatarViewerComponent,
    ReadingCreditsComponent,
    Via1PanelComponent,
  ],
  templateUrl: './translator-page.component.html',
  styleUrl: './translator-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TranslatorPageComponent implements OnInit, OnDestroy {
  private readonly router = inject(Router, { optional: true });
  private readonly signHub = inject(SignHubService);
  private readonly teaching = inject(Teaching);
  private readonly captureService = inject(HolisticCaptureService);
  private readonly textToSign = inject(TextToSignService);
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);
  private readonly shellStatus = inject(ShellStatusService);
  readonly speechRecognition = inject(SpeechRecognitionService);

  private readonly injector = inject(Injector);
  private readonly stage = viewChild<ElementRef<HTMLElement>>('stage');
  readonly fullScreen = signal(false);
  readonly fullscreenError = signal(false);
  readonly supportsFullscreen = document.fullscreenEnabled;

  documentInFullscreen() {
    return document.fullscreenElement === this.stage()?.nativeElement;
  }

  async toggleFullscreen(stage: HTMLElement) {
    this.fullscreenError.set(false);
    try {
      if (this.documentInFullscreen()) await document.exitFullscreen();
      else await stage.requestFullscreen();
    } catch {
      this.fullscreenError.set(true);
    }
  }

  private revealStage(playVideo = false) {
    afterNextRender(
      () => {
        const stage = this.stage()?.nativeElement;
        if (!stage || stage.hidden || this.translatorMode() !== 'text-to-sign') return;
        const media = stage.querySelector('video') ?? stage.querySelector('sb-avatar-viewer');
        const bounds = media?.getBoundingClientRect();
        if (bounds && (bounds.top < 0 || bounds.bottom > window.innerHeight)) {
          stage.focus({ preventScroll: true });
          const target = stage.offsetHeight <= window.innerHeight ? stage : media;
          target?.scrollIntoView?.({ block: 'center', behavior: 'instant' });
        }
        if (playVideo && this.isLocalDemoActive()) this.avatarViewer()?.autoplayFallbackVideo();
      },
      { injector: this.injector },
    );
  }

  private readonly videoRef = viewChild<ElementRef<HTMLVideoElement>>('webcamVideo');
  private readonly handOverlay = viewChild<ElementRef<HTMLCanvasElement>>('handOverlay');
  readonly showHandLines = signal(true);
  private readonly avatarViewer = viewChild(AvatarViewerComponent);
  private readonly captureSession = this.captureService.createSession();

  readonly personalTraining = inject(StudioPersonalModel);
  readonly personalMode = signal(false);
  readonly personalAvailable = computed(
    () =>
      this.personalTraining.ready() &&
      this.via1SourceLocale() === 'LIBRAS-BR' &&
      this.via1TargetLanguage() === 'pt-BR',
  );
  private readonly personalTurns = new TurnDetector();
  private readonly personalUpdate = signal<UnifiedTranslationResult | null>(null);
  private personalSequence = 0;

  openPersonalTraining(event: Event): void {
    if (!this.router) return;
    event.preventDefault();
    void this.router.navigate(['/training'], { queryParams: { tab: 'record' } });
  }

  selectPersonalMode(enabled: boolean): void {
    if (this.isStreaming() || this.isStartingCamera() || (enabled && !this.personalAvailable()))
      return;
    this.personalMode.set(enabled);
    this.personalTurns.reset();
    this.personalUpdate.set(null);
    this.localCameraStatus.set(null);
    if (!enabled) return;
    this.startInConversation.set(true);
    this.teaching.stop();
  }

  private processPersonalFrame(payload: HolisticFramePayload, time: number): void {
    if (!this.personalAvailable()) {
      this.stopPipeline();
      this.personalMode.set(false);
      this.cameraNotice.set('Seu treino pessoal não está mais disponível.');
      return;
    }
    if (payload.poseWorldLandmarks.length !== 99) {
      this.personalTurns.gap(time);
      return;
    }
    const resting = atRest(payload);
    const row = resting ? null : phraseFrame(payload);
    if (!resting && !row) {
      if (this.personalTurns.gap(time))
        this.cameraNotice.set('Perdi as mãos durante a frase. Repita.');
      return;
    }
    const before = this.personalTurns.stage;
    const clip = this.personalTurns.push(row, time);
    if (this.personalTurns.stage !== before && !clip) {
      const stage = this.personalTurns.stage;
      const message =
        stage === 'ready'
          ? 'Pode sinalizar um item treinado.'
          : stage === 'signing'
            ? 'Lendo sua frase. Baixe as mãos ao terminar.'
            : 'Baixe as mãos para começar.';
      this.cameraNotice.set(message);
      this.localCameraStatus.set({
        sessionId: this.sessionId,
        state: stage === 'signing' ? 'DETECTING_SIGN' : 'AWAITING_SIGN',
        message,
        confidence: 0,
      });
    }
    if (!clip) return;
    if (clip === 'retry') {
      this.cameraNotice.set('Captura interrompida. Baixe as mãos e repita.');
      this.localCameraStatus.set({
        sessionId: this.sessionId,
        state: 'UNRECOGNIZED_SIGN',
        message: 'Repita a frase',
        confidence: 0,
      });
      return;
    }
    const phrase = this.personalTraining.recognize(clip);
    if (!phrase) {
      this.cameraNotice.set(
        'Não reconheci um item do seu treino. Baixe as mãos e tente novamente.',
      );
      this.localCameraStatus.set({
        sessionId: this.sessionId,
        state: 'UNRECOGNIZED_SIGN',
        message: 'Sinal desconhecido ou ambíguo',
        confidence: 0,
      });
      return;
    }
    this.localCameraStatus.set(null);
    this.personalUpdate.set({
      sessionId: this.sessionId,
      sequenceId: ++this.personalSequence,
      tokenCount: 1,
      timestampMs: payload.timestampMs,
      conceptId: 'PERSONAL_PHRASE',
      provisionalGloss: phrase,
      refinedSentence: phrase,
      sourceLanguage: 'LIBRAS-BR',
      targetLanguage: 'pt-BR',
      directionalVector: null,
      confidence: 0,
      isFinal: true,
      isLowConfidence: false,
      recognitionSource: 'personal-local',
    });
    this.cameraNotice.set(
      'Sugestão do treino pessoal. Revise a mensagem; baixe as mãos antes da próxima frase.',
    );
  }

  readonly translatorMode = signal<TranslatorMode>('text-to-sign');
  readonly apiBaseUrl = signal(this.resolveApiBaseUrl());
  readonly startInConversation = signal(false);
  readonly conversationReplyText = signal<string | null>(null);
  readonly conversationReplyStatus = signal<'idle' | 'preparing' | 'ready' | 'unavailable'>('idle');
  readonly conversationReplyNotice = signal('');
  private replyRequest: AbortController | null = null;
  private replyReturnFocus: HTMLElement | null = null;
  private readonly resumedSession = signal<string | null>(null);
  readonly latestVia1Update = computed(() => {
    if (!this.isStreaming() || this.conversationReplyText() !== null) return null;
    const update = this.personalMode() ? this.personalUpdate() : this.signHub.latestTranslation();
    const session = this.resumedSession();
    return update && (!session || update.sessionId === session) ? update : null;
  });
  readonly hubCameraStatus = this.signHub.latestCameraStatus;
  readonly localCameraStatus = signal<CameraRecognitionStatusUpdate | null>(null);
  readonly effectiveCameraStatus = computed(() => {
    if (!this.isStreaming()) return null;
    const status =
      this.localCameraStatus() ?? (this.personalMode() ? null : this.hubCameraStatus());
    return this.ofThisTurn(status);
  });
  /** What the recognizer said last, even after the hands leave the picture for the person to answer it. */
  readonly recognizerStatus = computed(() =>
    this.isStreaming() && !this.personalMode() ? this.ofThisTurn(this.hubCameraStatus()) : null,
  );
  readonly connectionStatus = this.signHub.connectionStatus;
  readonly cameraConnectionLabel = computed(() => {
    if (this.personalMode()) return 'Reconhecimento local';
    switch (this.connectionStatus()) {
      case 'connected':
        return 'Serviço: Conectado';
      case 'connecting':
        return 'Serviço: Conectando...';
      case 'reconnecting':
        return 'Serviço: Reconectando...';
      case 'error':
        return 'Serviço: Erro de conexão';
      default:
        return 'Serviço: Desconectado';
    }
  });

  readonly via1SourceLocale = signal<Via1SourceSignLocale>('LIBRAS-BR');
  readonly via1TargetLanguage = signal<Via1TargetSpokenLanguage>('pt-BR');
  readonly cameraModelAvailable = computed(() =>
    this.via1SourceLocale() === 'ASL-US'
      ? this.shellStatus.cameraModels().asl
      : this.shellStatus.cameraModels().libras,
  );
  readonly canUseIllustratedDemo = computed(
    () => this.via2TargetLocale() === 'LIBRAS-BR' && this.via2SourceLanguage() === 'pt-BR',
  );
  readonly practiceExamples = TUTOR_REVIEWED_LESSONS.map((lesson) => lesson.title);
  readonly reportTypes = [
    'Sinal não reconhecido',
    'Resultado incorreto',
    'Direção ou negação incorreta',
    'Outro problema',
  ] as const;
  readonly reportType = signal<string>(this.reportTypes[0]);
  readonly reportDraft = signal('');
  readonly reportStatus = signal('');
  readonly reportPreview = computed(() => {
    const camera = this.translatorMode() === 'sign-to-text';
    const direction = camera ? 'Sinais → texto' : 'Texto → sinais';
    const languages = camera
      ? [this.via1SourceLocale(), this.via1TargetLanguage()]
      : [this.via2SourceLanguage(), this.via2TargetLocale()];
    return [
      'Relato de tradução · SignBridge',
      'Direção: ' + direction,
      'Idiomas: ' + languages.join(' → '),
      'Problema: ' + this.reportType(),
      ...(this.reportDraft().trim() ? ['Descrição: ' + this.reportDraft().trim()] : []),
    ].join('\n');
  });

  async copyTranslationReport(): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.reportPreview());
      this.reportStatus.set('Relato copiado. Nada foi enviado.');
    } catch {
      this.reportStatus.set(
        'Não foi possível copiar. Selecione o texto da prévia e copie manualmente.',
      );
    }
  }
  readonly workerStatus = this.captureSession.workerStatus;
  readonly workerFps = this.captureSession.workerFps;
  readonly isStreaming = this.captureSession.isStreaming;
  readonly isStartingCamera = signal(false);
  readonly cameraNotice = signal<string | null>(null);
  readonly cameraInstruction = computed(() => {
    // After signing, the hands go down on purpose.
    const read = this.recognizerStatus();
    if (read?.state === 'UNRECOGNIZED_SIGN' && read.run)
      return 'Confira os sinais que a câmera viu. Pode continuar sinalizando.';
    switch (this.effectiveCameraStatus()?.state) {
      case 'HANDS_OUT_OF_FRAME':
        return 'Mãos fora do quadro. Mantenha rosto, tronco e mãos visíveis.';
      case 'UNRECOGNIZED_SIGN':
        return 'Não reconhecemos esse sinal. Repita mais devagar.';
      default:
        return this.cameraNotice();
    }
  });
  readonly avatarFps = signal(0);
  readonly lastRttMs = signal(0);
  readonly p50RttMs = signal(0);
  readonly p95RttMs = signal(0);
  readonly e2eP50Ms = signal(0);
  readonly e2eP95Ms = signal(0);
  readonly framesReceivedByAvatar = signal(0);
  readonly hasLeftHand = signal(false);
  readonly isMirrored = signal(true);
  readonly subtitleText = signal('Digite uma frase ou escolha uma frase pronta.');

  // Text-to-sign state
  readonly via2InputText = signal('');
  readonly via2SourceLanguage = signal<Via2SourceLanguage>('pt-BR');
  readonly via2TargetLocale = signal<Via2TargetSignLocale>('LIBRAS-BR');
  readonly via2IsTranslating = signal(false);
  readonly via2Engine = signal('Aguardando entrada');
  readonly via2Error = signal<string | null>(null);
  readonly via2Items = signal<readonly TextToSignPlaybackItem[]>([]);
  readonly via2ActiveItem = signal('Aguardando sequência');
  readonly via2PlayedCount = signal(0);
  readonly via2TotalCount = signal(0);
  readonly coverageStatus = signal<PhraseCoverageStatus>('COVERED');
  readonly untranslatedSpans = signal<readonly string[]>([]);
  readonly ambiguityPrompt = signal<AmbiguityPrompt | null>(null);
  readonly preferVideoDemo = signal(false);
  readonly isLocalDemoActive = signal(false);
  readonly activeDemoPhraseLabel = signal(FEATURED_DEMO_PHRASE);
  readonly fallbackVideoUrl = signal<string | null>(null);
  readonly fallbackPosterUrl = signal<string | null>(
    'assets/videos/sinais/poster-ola-onde-fica-o-banheiro.jpg',
  );
  readonly fallbackCaptionVttUrl = signal<string | null>(null);
  readonly fallbackCoverageState = signal<'idle' | 'covered' | 'uncovered'>('idle');
  readonly fallbackUncoveredKind = signal<'phrase' | 'variant'>('phrase');
  readonly webglDiagnosticStatus = signal('Inicializando...');
  readonly availableVideoExamples = AVAILABLE_VIDEO_DEMO_PHRASES;
  readonly activeSituationId = signal<SituationId>('welcome');
  readonly situationGroups = SITUATION_PHRASE_GROUPS;
  readonly activeQuickPhrases = computed(() => {
    const group =
      this.situationGroups.find((g) => g.id === this.activeSituationId()) ??
      this.situationGroups[0];
    return group.phrases;
  });

  readonly primaryCtaLabel = computed(() =>
    this.via2IsTranslating() ? 'Traduzindo...' : 'Sinalizar frase',
  );

  readonly hasPendingValidation = computed(() =>
    this.via2Items().some(
      (item) =>
        item.validationStatus === 'PENDENTE_VALIDACAO' &&
        item.tokenKind !== 'PRESERVED_NUMBER_TIME' &&
        item.tokenKind !== 'UNCOVERED_TEXT',
    ),
  );

  private textRequest: AbortController | null = null;
  private cameraVersion = 0;
  private cameraReadiness: AbortController | null = null;
  readonly waitingForTextApi = signal(false);
  private pingTimerId: number | null = null;
  private readonly rttSamples: number[] = [];
  private readonly e2eSamples: number[] = [];
  private totalWorkerResults = 0;
  private consecutiveNoHandFrames = 0;
  private sessionId = `session-${Math.random().toString(36).slice(2, 10)}`;

  constructor() {
    effect(() => {
      const state = this.shellStatus.avatarStageState();
      void state;
    });
  }

  ngOnInit(): void {
    const params =
      typeof window !== 'undefined' ? new URLSearchParams(window.location.search) : null;
    if (params?.get('mode') === 'sign-to-text') {
      this.translatorMode.set('sign-to-text');
      this.startInConversation.set(params.get('conversation') === '1');
      if (params.get('personal') === '1' && this.personalAvailable()) this.selectPersonalMode(true);
    }
    if (params?.get('autostart') === '1') {
      this.translatorMode.set('sign-to-text');
    }
    const demoPhraseParam = params?.get('demoPhrase');
    if (demoPhraseParam && this.translatorMode() === 'text-to-sign') {
      this.openLocalLibrasDemo(demoPhraseParam, true);
      return;
    }
    const phraseParam = params?.get('phrase');
    if (phraseParam && this.translatorMode() === 'text-to-sign') {
      this.via2InputText.set(phraseParam);
      if (this.shellStatus.apiHealth() === 'offline') {
        this.openLocalLibrasDemo(phraseParam, false);
      } else {
        void this.translateAndPlayVia2();
      }
    }
  }

  ngOnDestroy(): void {
    this.closeConversationReply();
    this.cancelTextRequest();
    this.speechRecognition.stop();
    this.stopPipeline();
    this.teaching.stop();
  }

  setTranslatorMode(mode: TranslatorMode): void {
    if (this.translatorMode() === mode) return;
    this.closeConversationReply();
    this.cancelTextRequest();
    this.speechRecognition.stop();
    this.avatarViewer()?.stopSequence();
    this.stopPipeline();
    this.translatorMode.set(mode);
    if (mode === 'text-to-sign') {
      this.subtitleText.set(
        this.via2Items().length > 0
          ? `Sinais: ${this.via2Items()
              .map((item) => item.gloss)
              .join(' ')}`
          : 'Digite uma frase ou escolha uma frase pronta.',
      );
    } else {
      this.subtitleText.set('Inicie a câmera ou teste um exemplo para traduzir sinais.');
    }

    if (typeof requestAnimationFrame === 'function') {
      requestAnimationFrame(() => this.avatarViewer()?.refreshLayout());
    }
  }

  onModeKeydown(event: KeyboardEvent): void {
    if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
    event.preventDefault();
    const current = this.translatorMode();
    const mode: TranslatorMode =
      event.key === 'Home'
        ? 'text-to-sign'
        : event.key === 'End'
          ? 'sign-to-text'
          : current === 'text-to-sign'
            ? 'sign-to-text'
            : 'text-to-sign';
    this.setTranslatorMode(mode);
    (event.currentTarget as HTMLElement).parentElement
      ?.querySelector<HTMLElement>('#tab-' + mode)
      ?.focus();
  }

  editPhrase(): void {
    this.textInputRef()?.nativeElement.focus();
  }

  private readonly textInputRef = viewChild<ElementRef<HTMLInputElement>>('textInput');

  private cancelTextRequest(): void {
    const previous = this.textRequest;
    this.textRequest = null;
    previous?.abort();
    this.waitingForTextApi.set(false);
    this.via2IsTranslating.set(false);
  }

  private clearTextResult(): void {
    this.cancelTextRequest();
    this.avatarViewer()?.stopSequence();
    this.via2Error.set(null);
    this.via2Items.set([]);
    this.via2ActiveItem.set('Aguardando sequência');
    this.via2TotalCount.set(0);
    this.via2PlayedCount.set(0);
    this.via2Engine.set('Aguardando entrada');
    this.ambiguityPrompt.set(null);
    this.coverageStatus.set('COVERED');
    this.untranslatedSpans.set([]);
    this.isLocalDemoActive.set(false);
    this.fallbackVideoUrl.set(null);
    this.fallbackPosterUrl.set(null);
    this.fallbackCaptionVttUrl.set(null);
    this.fallbackCoverageState.set('idle');
    this.subtitleText.set('Digite uma frase ou escolha um exemplo.');
  }

  setSituationGroup(id: SituationId): void {
    this.activeSituationId.set(id);
  }

  toggleVideoDemoMode(): void {
    this.avatarViewer()?.stopSequence();
    this.preferVideoDemo.update((current) => !current);
  }

  runFeaturedDemo(): void {
    this.openLocalLibrasDemo(FEATURED_DEMO_PHRASE, true);
  }

  onRequestExamplePhrase(phrase: string): void {
    this.openLocalLibrasDemo(phrase, true);
  }

  openLocalLibrasDemo(phrase: string = FEATURED_DEMO_PHRASE, switchLocaleToLibrasBr = false): void {
    if (this.translatorMode() !== 'text-to-sign') return;
    this.clearTextResult();
    if (switchLocaleToLibrasBr) {
      this.via2TargetLocale.set('LIBRAS-BR');
    }

    const locale = this.via2TargetLocale();
    const entry = findLocalLibrasDemo(phrase, locale);
    this.via2Error.set(null);
    this.ambiguityPrompt.set(null);
    this.preferVideoDemo.set(true);

    if (!entry) {
      this.isLocalDemoActive.set(false);
      this.fallbackVideoUrl.set(null);
      this.fallbackCaptionVttUrl.set(null);
      this.fallbackCoverageState.set('uncovered');
      this.fallbackUncoveredKind.set(locale === 'LIBRAS-BR' ? 'phrase' : 'variant');
      this.via2Items.set([]);
      this.via2TotalCount.set(0);
      this.via2ActiveItem.set('Sem clipe gravado');
      this.subtitleText.set(
        locale === 'LIBRAS-BR'
          ? 'Sem clipe gravado para este exemplo. Escolha um dos exemplos disponíveis.'
          : `Ainda não há clipe em vídeo para ${locale}. Escolha um exemplo disponível em LIBRAS (BR).`,
      );
      return;
    }

    this.isLocalDemoActive.set(true);
    this.activeDemoPhraseLabel.set(entry.phrase);
    this.fallbackVideoUrl.set(entry.videoUrl);
    this.fallbackPosterUrl.set(entry.posterUrl);
    this.fallbackCaptionVttUrl.set(entry.vttUrl);
    this.fallbackCoverageState.set('covered');
    this.fallbackUncoveredKind.set('phrase');
    this.coverageStatus.set('COVERED');
    this.untranslatedSpans.set([]);
    this.via2Items.set(entry.items);
    this.via2Engine.set('Demonstração em Libras (local)');
    this.via2PlayedCount.set(0);
    this.via2TotalCount.set(entry.items.length);
    this.via2ActiveItem.set(entry.items[0]?.gloss ?? 'Demonstração');
    this.subtitleText.set(`“${entry.phrase}” · Sinais: ${entry.glossSummary}`);
    this.revealStage(true);
  }

  toggleMirror(): void {
    this.isMirrored.update((current) => !current);
  }

  toggleHandLines(): void {
    this.showHandLines.update((current) => !current);
    if (!this.showHandLines()) clearHandOverlay(this.handOverlay()?.nativeElement);
  }

  onPulseLeftHand(): void {
    this.avatarViewer()?.pulseTestLeftHand();
    this.framesReceivedByAvatar.set(this.avatarViewer()?.framesReceived() ?? 0);
    this.subtitleText.set('Pulso manual de mão esquerda aplicado no avatar de sinais.');
  }

  onVia2TextInput(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.via2InputText.set(input.value);
    this.clearTextResult();
  }

  onVia2SourceLanguageChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.via2SourceLanguage.set(select.value === 'en-US' ? 'en-US' : 'pt-BR');
    this.clearTextResult();
  }

  onVia2TargetLocaleChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const val = select.value;
    if (val === 'LIBRAS-BA' || val === 'LIBRAS-SP' || val === 'ASL-US') {
      this.via2TargetLocale.set(val);
    } else {
      this.via2TargetLocale.set('LIBRAS-BR');
    }

    if (this.isLocalDemoActive() && this.via2TargetLocale() !== 'LIBRAS-BR') {
      this.openLocalLibrasDemo(this.activeDemoPhraseLabel(), false);
    } else {
      this.clearTextResult();
    }
  }

  onTranslateTextSubmit(event: Event): void {
    event.preventDefault();
    void this.translateAndPlayVia2();
  }

  playQuickPhrase(phrase: string): void {
    this.via2InputText.set(phrase);
    const shouldUseLocalDemo =
      this.shellStatus.apiHealth() === 'offline' ||
      this.preferVideoDemo() ||
      this.shellStatus.avatarStageState() === 'unavailable';

    if (shouldUseLocalDemo) {
      this.openLocalLibrasDemo(phrase, false);
      return;
    }

    void this.translateAndPlayVia2();
  }

  chooseDisambiguation(optionId: string): void {
    void this.translateAndPlayVia2(optionId);
  }

  practiceInTutor(conceptId: string): void {
    if (!this.router) {
      return;
    }

    const params =
      typeof window !== 'undefined'
        ? new URLSearchParams(window.location.search)
        : new URLSearchParams();
    const queryParams: Record<string, string> = {
      tab: 'tutor',
      concept: conceptId,
      locale: this.via2TargetLocale(),
    };
    const phrase =
      this.via2InputText().trim() || (this.isLocalDemoActive() ? this.activeDemoPhraseLabel() : '');
    if (phrase) {
      queryParams['fromPhrase'] = phrase;
    }
    const apiParam = params.get('api');
    if (apiParam) {
      queryParams['api'] = apiParam;
    }
    const webglParam = params.get('webgl');
    if (webglParam) {
      queryParams['webgl'] = webglParam;
    }
    void this.router.navigate(['/training'], { queryParams });
  }

  onToggleVoiceInput(): void {
    if (this.speechRecognition.isListening()) {
      this.speechRecognition.stop();
      return;
    }

    this.via2Error.set(null);
    this.speechRecognition.start(this.via2SourceLanguage(), (finalTranscript) => {
      if (this.translatorMode() !== 'text-to-sign') return;
      this.via2InputText.set(finalTranscript);
      void this.translateAndPlayVia2();
    });
  }

  onStopAvatarSequence(): void {
    this.avatarViewer()?.stopSequence();
    this.via2ActiveItem.set('Interrompido');
  }

  formatGlossStatus(item: TextToSignPlaybackItem): string {
    if (item.tokenKind === 'PRESERVED_NUMBER_TIME') {
      return 'Mantido em texto';
    }
    if (item.tokenKind === 'UNCOVERED_TEXT') {
      return 'Sem sinal disponível';
    }
    return item.validationStatus === 'PENDENTE_VALIDACAO' ? 'Em revisão' : 'Validado';
  }

  formatDirectionLabel(direction: string): string {
    if (direction === '1S_TO_2S') {
      return 'Eu → Você';
    }
    if (direction === '2S_TO_1S') {
      return 'Você → Eu';
    }
    if (direction === 'LEFT_TO_RIGHT') {
      return 'Esquerda → Direita';
    }
    if (direction === 'RIGHT_TO_LEFT') {
      return 'Direita → Esquerda';
    }
    return '';
  }

  isPracticeableSign(item: TextToSignPlaybackItem): boolean {
    return (
      !item.isFingerspelling &&
      item.tokenKind !== 'PRESERVED_NUMBER_TIME' &&
      item.tokenKind !== 'UNCOVERED_TEXT' &&
      this.via2TargetLocale() === 'LIBRAS-BR' &&
      findTutorLesson(item.conceptId) !== null
    );
  }

  async translateAndPlayVia2(disambiguationChoice: string | null = null): Promise<void> {
    if (this.translatorMode() !== 'text-to-sign') return;
    const trimmed = this.via2InputText().trim();
    this.clearTextResult();
    if (!trimmed) {
      this.via2Error.set('Digite uma frase ou escolha um exemplo para sinalizar.');
      return;
    }

    this.via2IsTranslating.set(true);
    this.via2Error.set(null);
    this.via2PlayedCount.set(0);

    const apiBaseUrl = this.resolveApiBaseUrl();
    const request = new AbortController();
    this.textRequest = request;
    let timeout: ReturnType<typeof setTimeout> | undefined;
    try {
      if (this.needsApiStart(apiBaseUrl)) {
        this.waitingForTextApi.set(true);
        const ready = await this.waitForApi(apiBaseUrl, request.signal);
        if (this.textRequest !== request) return;
        this.waitingForTextApi.set(false);
        if (!ready) throw new Error('O serviço de tradução não respondeu');
      }
      const response = await Promise.race([
        this.textToSign.translate(
          apiBaseUrl,
          {
            text: trimmed,
            sourceLanguage: this.via2SourceLanguage(),
            targetSignLocale: this.via2TargetLocale(),
            disambiguationChoice,
          },
          request.signal,
        ),
        new Promise<never>((_, reject) => {
          timeout = setTimeout(() => {
            request.abort();
            reject(new Error('Tempo limite de tradução'));
          }, 10000);
        }),
      ]);
      if (this.textRequest !== request) return;

      this.shellStatus.confirmApiReady(apiBaseUrl);
      this.via2Items.set(response.items);
      this.via2Engine.set(response.cacheHit ? `${response.engine} (cache)` : response.engine);

      const status: PhraseCoverageStatus = response.coverageStatus ?? 'COVERED';
      this.coverageStatus.set(status);
      this.untranslatedSpans.set(response.untranslatedSpans ?? []);
      this.ambiguityPrompt.set(response.ambiguityPrompt ?? null);

      if (status === 'AMBIGUOUS' && response.ambiguityPrompt) {
        this.fallbackVideoUrl.set(null);
        this.fallbackCaptionVttUrl.set(null);
        this.fallbackCoverageState.set('idle');
        this.via2TotalCount.set(0);
        this.avatarViewer()?.stopSequence();
        this.subtitleText.set(`Precisamos de contexto: ${response.ambiguityPrompt.question}`);
        return;
      }

      const resolvedVideo = resolveReviewedLibrasVideo(
        trimmed,
        response.targetSignLocale,
        response.reviewedVideoUrl,
        response.reviewedCaptionVttUrl,
      );

      if (status === 'UNCOVERED') {
        this.isLocalDemoActive.set(false);
        this.fallbackVideoUrl.set(null);
        this.fallbackCaptionVttUrl.set(null);
        this.fallbackCoverageState.set('uncovered');
        this.fallbackUncoveredKind.set(
          response.targetSignLocale === 'LIBRAS-BR' ? 'phrase' : 'variant',
        );
        this.revealStage();
        this.via2TotalCount.set(0);
        this.avatarViewer()?.stopSequence();
        this.subtitleText.set(
          `Ainda não temos esta frase em Libras. Trecho preservado em texto: ${trimmed}`,
        );
        return;
      }

      this.isLocalDemoActive.set(false);
      if (resolvedVideo) {
        this.activeDemoPhraseLabel.set(trimmed);
        this.fallbackVideoUrl.set(resolvedVideo.videoUrl);
        this.fallbackPosterUrl.set(resolvedVideo.posterUrl);
        this.fallbackCaptionVttUrl.set(resolvedVideo.vttUrl);
        this.fallbackCoverageState.set('covered');
        this.fallbackUncoveredKind.set('phrase');
      } else {
        this.fallbackVideoUrl.set(null);
        this.fallbackCaptionVttUrl.set(null);
        this.fallbackCoverageState.set('uncovered');
        this.fallbackUncoveredKind.set(
          response.targetSignLocale === 'LIBRAS-BR' ? 'phrase' : 'variant',
        );
      }

      const queue = expandPlaybackItemsToQueue(
        response.items,
        apiBaseUrl,
        response.crossFadeSeconds,
        response.targetSignLocale,
      );
      this.via2TotalCount.set(queue.length);

      const summaryGloss = response.items
        .map((item) => (item.isFingerspelling ? `[${item.gloss}]` : item.gloss))
        .join(' ');
      this.subtitleText.set(`${trimmed} · Sinais (${response.targetSignLocale}): ${summaryGloss}`);

      this.revealStage();
      this.avatarViewer()?.playSequence(queue);
    } catch (err: unknown) {
      if (this.textRequest !== request) return;
      const reason = err instanceof Error ? err.message : String(err);
      const isHttpError = reason.includes('(HTTP ');
      if (!isHttpError) {
        this.via2Engine.set('Tradução ao vivo indisponível');
        this.via2Error.set('Tradução ao vivo indisponível. Você ainda pode ver os exemplos.');
        if (this.subtitleText().startsWith('Não foi possível')) {
          this.subtitleText.set('Escolha um exemplo em Libras para assistir à demonstração.');
        }
      } else {
        this.via2Error.set('Não foi possível traduzir. Seu texto foi mantido. Tente novamente.');
      }
    } finally {
      clearTimeout(timeout);
      if (this.textRequest === request) {
        this.textRequest = null;
        this.waitingForTextApi.set(false);
        this.via2IsTranslating.set(false);
      }
    }
  }

  onAvatarStageStateChanged(state: AvatarStageState): void {
    this.shellStatus.avatarStageState.set(state);
  }

  onWebglDiagnosticChanged(status: string): void {
    this.webglDiagnosticStatus.set(status);
  }

  onActiveClipChanged(label: string | null): void {
    if (label) {
      this.via2ActiveItem.set(label);
    } else if (this.via2TotalCount() > 0 && this.via2PlayedCount() >= this.via2TotalCount()) {
      this.via2ActiveItem.set('Sequência concluída');
    } else {
      this.via2ActiveItem.set('Aguardando sequência');
    }
  }

  onPlayedCountChanged(count: number): void {
    this.via2PlayedCount.set(count);
  }

  onVia1Subtitle(text: string): void {
    if (this.conversationReplyText() !== null) return;
    const cleaned = text.replace(/^Via\s+\d+\s*\([^)]+\):\s*/i, '').trim();
    this.subtitleText.set(cleaned || text);
  }

  async prepareConversationReply(text: string): Promise<void> {
    const trimmed = text.trim();
    if (!trimmed || this.translatorMode() !== 'sign-to-text') return;
    if (this.conversationReplyText() === null)
      this.replyReturnFocus = document.activeElement as HTMLElement | null;
    this.replyRequest?.abort();
    const request = new AbortController();
    this.replyRequest = request;
    this.conversationReplyText.set(trimmed);
    this.conversationReplyStatus.set('preparing');
    this.conversationReplyNotice.set('Preparando a resposta em Libras…');
    this.avatarViewer()?.stopSequence();
    afterNextRender(
      () => {
        if (this.replyRequest === request) this.stage()?.nativeElement.focus();
      },
      { injector: this.injector },
    );
    const base = this.resolveApiBaseUrl();
    let timeout: ReturnType<typeof setTimeout> | undefined;
    try {
      if (this.needsApiStart(base)) {
        this.conversationReplyNotice.set('Iniciando o serviço. A primeira conexão pode demorar…');
        const ready = await this.waitForApi(base, request.signal);
        if (this.replyRequest !== request) return;
        if (!ready) throw new Error('Serviço indisponível');
        this.conversationReplyNotice.set('Preparando a resposta em Libras…');
      }
      timeout = setTimeout(() => request.abort(), 12000);
      const response = await this.textToSign.translate(
        base,
        {
          text: trimmed,
          sourceLanguage: 'pt-BR',
          targetSignLocale: 'LIBRAS-BR',
        },
        request.signal,
      );
      if (this.replyRequest !== request) return;
      // No default COVERED, no partial playback, and no silently dropped tokens.
      const complete =
        response.coverageStatus === 'COVERED' &&
        response.targetSignLocale === 'LIBRAS-BR' &&
        !response.untranslatedSpans?.length &&
        !response.ambiguityPrompt &&
        response.items.length > 0 &&
        response.items.every(
          (item) =>
            !['UNCOVERED_TEXT', 'PRESERVED_NUMBER_TIME'].includes(item.tokenKind ?? '') &&
            (item.isFingerspelling
              ? item.letterClipUrls.length ===
                  normalizeAsciiUpperLetters(item.fingerspellingWord ?? item.gloss).length &&
                item.letterClipUrls.length > 0 &&
                item.letterClipUrls.every(Boolean)
              : !!item.clipUrl),
        );
      const queue = complete
        ? expandPlaybackItemsToQueue(
            response.items,
            base,
            response.crossFadeSeconds,
            response.targetSignLocale,
          )
        : [];
      if (!complete || queue.length < response.items.length) {
        this.conversationReplyStatus.set('unavailable');
        this.conversationReplyNotice.set(
          'Não há cobertura completa para esta resposta. O texto original foi mantido; nenhum trecho incompleto foi sinalizado.',
        );
        return;
      }
      this.conversationReplyStatus.set('ready');
      this.conversationReplyNotice.set(
        'Sequência experimental do avatar; os movimentos ainda precisam de validação em Libras.',
      );
      afterNextRender(
        () => {
          if (this.replyRequest !== request) return;
          this.avatarViewer()?.refreshLayout();
          this.avatarViewer()?.playSequence(queue);
        },
        { injector: this.injector },
      );
    } catch {
      if (this.replyRequest !== request) return;
      this.conversationReplyStatus.set('unavailable');
      this.conversationReplyNotice.set(
        'Não foi possível preparar a resposta. O texto original foi mantido.',
      );
    } finally {
      clearTimeout(timeout);
    }
  }

  closeConversationReply(): void {
    if (this.conversationReplyText() === null) return;
    this.replyRequest?.abort();
    this.replyRequest = null;
    this.avatarViewer()?.stopSequence();
    // Keep the camera and MediaPipe running but isolate the next recognition turn.
    this.resetRecognitionTurn();
    this.conversationReplyText.set(null);
    this.conversationReplyStatus.set('idle');
    this.conversationReplyNotice.set('');
    this.replyReturnFocus?.focus();
    this.replyReturnFocus = null;
  }

  private ofThisTurn(
    status: CameraRecognitionStatusUpdate | null,
  ): CameraRecognitionStatusUpdate | null {
    return status && (!status.sessionId || status.sessionId === this.resumedSession())
      ? status
      : null;
  }

  resetRecognitionTurn(): void {
    if (!this.isStreaming()) return;
    this.sessionId = `session-${Math.random().toString(36).slice(2, 10)}`;
    this.resumedSession.set(this.sessionId);
    this.localCameraStatus.set(null);
    this.signHub.clearRecognitionStatus();
    this.personalTurns.reset();
    this.personalUpdate.set(null);
    this.cameraNotice.set(
      this.personalMode()
        ? 'Baixe as mãos antes do próximo item.'
        : 'Câmera ativa. Faça o próximo sinal.',
    );
  }

  onVia1SourceLocaleChanged(locale: Via1SourceSignLocale): void {
    this.closeConversationReply();
    if (this.personalMode() && locale !== 'LIBRAS-BR') {
      this.stopPipeline();
      this.personalMode.set(false);
    }
    this.via1SourceLocale.set(locale);
    this.resetRecognitionTurn();
  }

  onVia1TargetLanguageChanged(language: Via1TargetSpokenLanguage): void {
    if (this.personalMode() && language !== 'pt-BR') {
      this.stopPipeline();
      this.personalMode.set(false);
    }
    this.via1TargetLanguage.set(language);
    this.resetRecognitionTurn();
  }

  onVia1PresetTriggered(tokens: readonly GlossToSentenceToken[]): void {
    if (
      this.translatorMode() !== 'sign-to-text' ||
      tokens.length === 0 ||
      this.conversationReplyText() !== null
    ) {
      return;
    }

    const locale = this.via1SourceLocale();
    const encodedLocale = encodeURIComponent(locale);
    const playbackItems: TextToSignPlaybackItem[] = tokens.map((token) => ({
      conceptId: token.conceptId,
      gloss: token.gloss,
      isFingerspelling: false,
      fingerspellingWord: null,
      directionalVector: token.directionalVector,
      facialExpressionHint: token.facialExpressionHint,
      validationStatus: 'PENDENTE_VALIDACAO',
      usedRegionalFallback: false,
      clipUrl: `/api/clips/concepts/${token.conceptId.toLowerCase()}.glb?locale=${encodedLocale}`,
      letterClipUrls: [],
    }));

    const queue = expandPlaybackItemsToQueue(playbackItems, this.resolveApiBaseUrl(), 0.22, locale);
    this.avatarViewer()?.playSequence(queue);
  }

  async startPipeline(): Promise<void> {
    if (this.translatorMode() !== 'sign-to-text' || this.isStreaming() || this.isStartingCamera()) {
      return;
    }

    if (this.personalMode() && !this.personalAvailable()) return;
    if (!this.personalMode() && this.cameraModelAvailable() === false) {
      this.cameraNotice.set(
        'Não há um modelo carregado para esta língua. Você ainda pode digitar ou experimentar uma simulação.',
      );
      return;
    }

    if (this.conversationReplyText() !== null) this.closeConversationReply();
    this.sessionId = `session-${Math.random().toString(36).slice(2, 10)}`;
    this.resumedSession.set(this.sessionId);
    const version = ++this.cameraVersion;
    const isCurrent = () => version === this.cameraVersion;
    this.isStartingCamera.set(true);
    this.cameraNotice.set(
      this.personalMode()
        ? 'Preparando reconhecimento local...'
        : 'Conectando ao serviço de reconhecimento...',
    );
    this.personalTurns.reset();
    this.personalUpdate.set(null);

    const apiBaseUrl = this.resolveApiBaseUrl();
    try {
      if (!this.personalMode()) {
        if (this.needsApiStart(apiBaseUrl)) {
          const readiness = new AbortController();
          this.cameraReadiness = readiness;
          this.cameraNotice.set(
            'Iniciando o serviço de reconhecimento… A primeira conexão pode demorar.',
          );
          const ready = await this.waitForApi(apiBaseUrl, readiness.signal);
          if (!isCurrent()) return;
          this.cameraReadiness = null;
          if (!ready) throw new Error('O serviço de reconhecimento não respondeu');
          this.cameraNotice.set('Conectando ao serviço de reconhecimento...');
        }
        await this.signHub.connect(apiBaseUrl);
        if (!isCurrent()) return;
        this.shellStatus.confirmApiReady(apiBaseUrl);
      }
      this.cameraNotice.set('Aguardando permissão da câmera...');
    } catch {
      if (!isCurrent()) return;
      this.isStartingCamera.set(false);
      this.cameraNotice.set(
        'Serviço de reconhecimento indisponível. Você pode digitar ou experimentar uma simulação.',
      );
      return;
    }

    const started = await this.captureSession.start({
      videoElement: this.videoRef()?.nativeElement ?? null,
      audio: false,
      sessionId: this.sessionId,
      getSourceLanguage: () => this.via1SourceLocale(),
      getIsMirrored: () => this.isMirrored(),
      includeHandImageLandmarks: () => this.showHandLines(),
      onFrame: (payload, capturedAtMs, hands) => {
        if (isCurrent()) this.handleCapturedFrame(payload, capturedAtMs, hands);
      },
    });

    if (!isCurrent()) return;
    this.isStartingCamera.set(false);
    if (started) {
      this.cameraNotice.set(
        this.personalMode()
          ? 'Baixe as mãos para começar. Seus pontos ficam no navegador.'
          : 'Câmera ativa. Enquadre tronco, mãos e rosto para sinalizar.',
      );
      if (this.personalMode()) return;
      // Warm up hub ping after MediaPipe graph initialization before sampling steady-state RTT
      await this.signHub.ping().catch(() => 0);
      if (isCurrent()) await this.measureRttOnce();
      if (isCurrent()) this.startPeriodicPing();
    } else {
      this.cameraNotice.set(this.workerStatus());
      void this.signHub.disconnect().catch(() => undefined);
    }
  }

  stopPipeline(): void {
    this.cameraVersion++;
    this.cameraReadiness?.abort();
    this.cameraReadiness = null;
    this.isStartingCamera.set(false);
    this.cameraNotice.set(null);
    if (this.pingTimerId !== null) {
      window.clearInterval(this.pingTimerId);
      this.pingTimerId = null;
    }

    this.captureSession.stop(true);
    this.teaching.pause();
    this.personalTurns.reset();
    this.personalUpdate.set(null);
    clearHandOverlay(this.handOverlay()?.nativeElement);
    this.consecutiveNoHandFrames = 0;
    this.localCameraStatus.set(null);
    void this.signHub.disconnect().catch(() => undefined);
  }

  onAvatarFpsChanged(fps: number): void {
    this.avatarFps.set(fps);
  }

  private handleCapturedFrame(
    payload: HolisticFramePayload,
    capturedAtMs: number,
    hands?: HandImageLandmarks,
  ): void {
    const canvas = this.handOverlay()?.nativeElement;
    const video = this.videoRef()?.nativeElement;
    if (this.showHandLines() && canvas && video && hands) {
      drawHandOverlay(canvas, video.videoWidth, video.videoHeight, hands);
    }
    this.totalWorkerResults++;
    const e2eMs = Math.max(0, performance.now() - capturedAtMs);

    const hasLeft = payload.leftHandWorldLandmarks.length >= 63;
    const hasRight = payload.rightHandWorldLandmarks.length >= 63;
    this.hasLeftHand.set(hasLeft);

    if (!hasLeft && !hasRight) {
      this.consecutiveNoHandFrames++;
      if (this.consecutiveNoHandFrames >= 3) {
        this.localCameraStatus.set({
          state: 'HANDS_OUT_OF_FRAME',
          message: 'Mãos fora do quadro',
          confidence: 0,
        });
      }
    } else {
      this.consecutiveNoHandFrames = 0;
      if (this.localCameraStatus()?.state === 'HANDS_OUT_OF_FRAME') {
        this.localCameraStatus.set(null);
      }
    }

    const viewer = this.avatarViewer();
    if (viewer && this.conversationReplyText() === null) {
      viewer.applyLocalHolisticFrame(payload);
      this.framesReceivedByAvatar.set(viewer.framesReceived());
    }

    if (this.totalWorkerResults > 1) {
      this.recordE2eLatency(e2eMs);
    }

    if (!this.personalMode()) this.teaching.see(payload);

    // Stream fire-and-forget at 30 FPS without blocking MediaPipe or echoing payloads back.
    if (this.conversationReplyText() === null) {
      if (this.personalMode()) {
        this.processPersonalFrame(payload, capturedAtMs);
        return; // Never stream personal biometric landmarks to the server.
      }
      this.signHub.sendHolisticFrame(
        { ...payload, sessionId: this.sessionId },
        this.via1TargetLanguage(),
      );
    }
  }

  private startPeriodicPing(): void {
    if (this.pingTimerId !== null) {
      return;
    }

    this.pingTimerId = window.setInterval(() => {
      void this.measureRttOnce();
    }, 800);
  }

  private async measureRttOnce(): Promise<void> {
    try {
      const rttMs = await this.signHub.ping();
      this.recordHubRtt(rttMs);
    } catch {
      // Ignore transient ping failure during reconnects
    }
  }

  private needsApiStart(base: string): boolean {
    return isRenderApi(base) && !this.shellStatus.hasRecentApiResponse(base);
  }

  private async waitForApi(base: string, signal: AbortSignal): Promise<boolean> {
    if (this.shellStatus.apiHealth() !== 'ready') this.shellStatus.apiHealth.set('starting');
    const result = await readApiJson({
      base,
      path: '/health',
      fetchFn: this.fetchFn,
      signal,
      timeoutMs: 6000,
      decode: (value) => ((value as { status?: unknown } | null)?.status === 'ok' ? true : null),
    });
    if (signal.aborted) return false;
    if (result) this.shellStatus.confirmApiReady(base);
    else if (!this.shellStatus.hasRecentApiResponse(base))
      this.shellStatus.apiHealth.set('offline');
    return result === true;
  }

  private resolveApiBaseUrl(): string {
    return resolveSignBridgeApiBaseUrl();
  }

  private recordHubRtt(rttMs: number): void {
    const rounded = Number(rttMs.toFixed(2));
    this.lastRttMs.set(rounded);
    this.rttSamples.push(rounded);
    if (this.rttSamples.length > 100) {
      this.rttSamples.shift();
    }
    this.p50RttMs.set(computePercentile(this.rttSamples, 0.5));
    this.p95RttMs.set(computePercentile(this.rttSamples, 0.95));
  }

  private recordE2eLatency(e2eMs: number): void {
    const rounded = Number(e2eMs.toFixed(2));
    this.e2eSamples.push(rounded);
    if (this.e2eSamples.length > 100) {
      this.e2eSamples.shift();
    }
    this.e2eP50Ms.set(computePercentile(this.e2eSamples, 0.5));
    this.e2eP95Ms.set(computePercentile(this.e2eSamples, 0.95));
  }
}
