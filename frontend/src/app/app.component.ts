import {
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  NgZone,
  OnDestroy,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { NavigationEnd, Router, RouterOutlet } from '@angular/router';
import { filter, Subscription } from 'rxjs';
import { expandPlaybackItemsToQueue } from './avatar/animation-queue.controller';
import { AvatarStageState, AvatarViewerComponent } from './avatar/avatar-viewer.component';
import { resolveSignBridgeApiBaseUrl } from './config/api-base-url';
import { HolisticFramePayload, WorkerOutboundMessage } from './contracts/holistic.contracts';
import { computeAverageFps, computePercentile } from './telemetry/telemetry.utils';
import {
  GlossToSentenceToken,
  Via1SourceSignLocale,
  Via1TargetSpokenLanguage,
} from './translation/gloss-to-sentence.contracts';
import { SpeechRecognitionService } from './translation/speech-recognition.service';
import {
  TextToSignPlaybackItem,
  Via2SourceLanguage,
  Via2TargetSignLocale,
} from './translation/text-to-sign.contracts';
import { SIGNBRIDGE_FETCH_FN, TextToSignService } from './translation/text-to-sign.service';
import { Via1PanelComponent } from './translation/via1-panel.component';
import { SignHubService } from './transport/sign-hub.service';
import { VISION_WORKER_FACTORY } from './vision/vision-worker.factory';

export type ApiHealthState = 'checking' | 'ready' | 'offline';
export type TranslatorMode = 'text-to-sign' | 'sign-to-text';

@Component({
  selector: 'sb-root',
  standalone: true,
  imports: [AvatarViewerComponent, Via1PanelComponent, RouterOutlet],
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppComponent implements OnInit, OnDestroy {
  private readonly router = inject(Router, { optional: true });
  private readonly signHub = inject(SignHubService);
  private readonly createWorker = inject(VISION_WORKER_FACTORY);
  private readonly textToSign = inject(TextToSignService);
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);
  readonly speechRecognition = inject(SpeechRecognitionService);
  private readonly ngZone = inject(NgZone);

  private readonly videoRef = viewChild<ElementRef<HTMLVideoElement>>('webcamVideo');
  private readonly avatarViewer = viewChild(AvatarViewerComponent);

  readonly title = signal('SignBridge 3D');
  readonly activeRoute = signal<'translator' | 'training' | 'room'>(this.detectActiveRoute());
  readonly translatorMode = signal<TranslatorMode>('text-to-sign');
  readonly apiBaseUrl = signal(this.resolveApiBaseUrl());
  readonly apiHealth = signal<ApiHealthState>('checking');
  readonly latestVia1Update = this.signHub.latestTranslation;
  readonly connectionStatus = this.signHub.connectionStatus;
  readonly avatarStageState = signal<AvatarStageState>('loading');
  readonly via1SourceLocale = signal<Via1SourceSignLocale>('LIBRAS-BR');
  readonly via1TargetLanguage = signal<Via1TargetSpokenLanguage>('pt-BR');
  readonly workerStatus = signal('Aguardando inicialização');
  readonly workerFps = signal(0);
  readonly avatarFps = signal(0);
  readonly lastRttMs = signal(0);
  readonly p50RttMs = signal(0);
  readonly p95RttMs = signal(0);
  readonly e2eP50Ms = signal(0);
  readonly e2eP95Ms = signal(0);
  readonly framesReceivedByAvatar = signal(0);
  readonly hasLeftHand = signal(false);
  readonly isStreaming = signal(false);
  readonly isMirrored = signal(true);
  readonly subtitleText = signal(
    'Digite ou dite uma frase para acompanhar a tradução em sinais e legenda.',
  );

  readonly cameraStatusLabel = computed(() => {
    switch (this.connectionStatus()) {
      case 'connected':
        return 'Câmera: Conectado';
      case 'connecting':
        return 'Câmera: Conectando...';
      case 'reconnecting':
        return 'Câmera: Reconectando...';
      case 'error':
        return 'Câmera: Erro de conexão';
      default:
        return 'Câmera: Desconectado';
    }
  });

  readonly avatarHeaderLabel = computed(() => {
    switch (this.avatarStageState()) {
      case 'loading':
        return 'Avatar: Carregando';
      case 'playing':
        return 'Avatar: Reproduzindo';
      case 'unavailable':
        return 'Avatar: Indisponível';
      default:
        return 'Avatar: Pronto';
    }
  });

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
  readonly hasPendingValidation = computed(() =>
    this.via2Items().some((item) => item.validationStatus === 'PENDENTE_VALIDACAO'),
  );
  readonly quickPhrases: readonly string[] = [
    'Olá, preciso de ajuda',
    'Quero água, por favor',
    'Estou com dor de cabeça',
    'Eu te ajudo',
    'quero água Gabriel',
  ];

  private worker: Worker | null = null;
  private workerReady = false;
  private workerBusy = false;
  private mediaStream: MediaStream | null = null;
  private captureCanvas: OffscreenCanvas | null = null;
  private captureCtx: OffscreenCanvasRenderingContext2D | null = null;
  private captureTimerId: number | null = null;
  private pendingSentAtMs = 0;
  private lastWorkerTickMs = 0;

  private readonly rttSamples: number[] = [];
  private readonly e2eSamples: number[] = [];
  private readonly workerIntervals: number[] = [];
  private totalWorkerResults = 0;
  private routerSubscription: Subscription | null = null;
  private readonly sessionId = `session-${Math.random().toString(36).slice(2, 10)}`;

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
      this.apiHealth.set('ready');
    }

    const params =
      typeof window !== 'undefined' ? new URLSearchParams(window.location.search) : null;
    if (params?.get('mode') === 'sign-to-text') {
      this.translatorMode.set('sign-to-text');
    }
    if (params?.get('autostart') === '1') {
      this.translatorMode.set('sign-to-text');
      void this.startPipeline();
    }
  }

  ngOnDestroy(): void {
    this.routerSubscription?.unsubscribe();
    this.routerSubscription = null;
    this.speechRecognition.stop();
    this.stopPipeline();
    void this.signHub.disconnect();
  }

  navigateTo(path: '/' | '/training' | '/room'): void {
    this.activeRoute.set(this.classifyUrl(path));
    if (!this.router) {
      return;
    }

    const query = typeof window !== 'undefined' ? window.location.search : '';
    void this.router.navigateByUrl(`${path}${query}`);
  }

  setTranslatorMode(mode: TranslatorMode): void {
    this.translatorMode.set(mode);
    if (mode === 'text-to-sign') {
      this.subtitleText.set(
        this.via2Items().length > 0
          ? `Sinais: ${this.via2Items()
              .map((item) => item.gloss)
              .join(' ')}`
          : 'Digite ou dite uma frase para acompanhar a tradução em sinais e legenda.',
      );
    } else {
      this.subtitleText.set('Inicie a câmera ou escolha um exemplo para traduzir sinais.');
    }

    if (typeof requestAnimationFrame === 'function') {
      requestAnimationFrame(() => this.avatarViewer()?.refreshLayout());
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

  async checkApiHealth(): Promise<void> {
    this.apiHealth.set('checking');
    try {
      const normalized = this.resolveApiBaseUrl().replace(/\/+$/, '');
      const res = await this.fetchFn(`${normalized}/health`, { method: 'GET' });
      this.apiHealth.set(res.ok ? 'ready' : 'offline');
    } catch {
      this.apiHealth.set('offline');
    }
  }

  toggleMirror(): void {
    this.isMirrored.update((current) => !current);
  }

  onPulseLeftHand(): void {
    this.avatarViewer()?.pulseTestLeftHand();
    this.framesReceivedByAvatar.set(this.avatarViewer()?.framesReceived() ?? 0);
    this.subtitleText.set('Pulso manual de mão esquerda aplicado no avatar 3D.');
  }

  onVia2TextInput(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.via2InputText.set(input.value);
  }

  onVia2SourceLanguageChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    this.via2SourceLanguage.set(select.value === 'en-US' ? 'en-US' : 'pt-BR');
  }

  onVia2TargetLocaleChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const val = select.value;
    if (val === 'LIBRAS-BA' || val === 'LIBRAS-SP' || val === 'ASL-US') {
      this.via2TargetLocale.set(val);
    } else {
      this.via2TargetLocale.set('LIBRAS-BR');
    }
  }

  onTranslateTextSubmit(event: Event): void {
    event.preventDefault();
    void this.translateAndPlayVia2();
  }

  playQuickPhrase(phrase: string): void {
    this.via2InputText.set(phrase);
    void this.translateAndPlayVia2();
  }

  onToggleVoiceInput(): void {
    if (this.speechRecognition.isListening()) {
      this.speechRecognition.stop();
      return;
    }

    this.via2Error.set(null);
    this.speechRecognition.start(this.via2SourceLanguage(), (finalTranscript) => {
      this.via2InputText.set(finalTranscript);
      void this.translateAndPlayVia2();
    });
  }

  onStopAvatarSequence(): void {
    this.avatarViewer()?.stopSequence();
    this.via2ActiveItem.set('Interrompido');
  }

  formatGlossStatus(status: string): string {
    return status === 'PENDENTE_VALIDACAO' ? 'Em revisão' : 'Validado';
  }

  formatDirectionLabel(direction: string): string {
    if (direction === '1S_TO_2S') {
      return 'Eu → Você';
    }
    if (direction === '2S_TO_1S') {
      return 'Você → Eu';
    }
    return '';
  }

  async translateAndPlayVia2(): Promise<void> {
    const trimmed = this.via2InputText().trim();
    if (!trimmed) {
      this.via2Error.set('Digite ou dite uma frase para sinalizar no avatar.');
      return;
    }

    this.via2IsTranslating.set(true);
    this.via2Error.set(null);
    this.via2PlayedCount.set(0);

    const apiBaseUrl = this.resolveApiBaseUrl();
    try {
      const response = await this.textToSign.translate(apiBaseUrl, {
        text: trimmed,
        sourceLanguage: this.via2SourceLanguage(),
        targetSignLocale: this.via2TargetLocale(),
      });

      this.apiHealth.set('ready');
      this.via2Items.set(response.items);
      this.via2Engine.set(response.cacheHit ? `${response.engine} (cache)` : response.engine);

      const queue = expandPlaybackItemsToQueue(
        response.items,
        apiBaseUrl,
        response.crossFadeSeconds,
      );
      this.via2TotalCount.set(queue.length);

      const summaryGloss = response.items
        .map((item) => (item.isFingerspelling ? `[${item.gloss}]` : item.gloss))
        .join(' ');
      this.subtitleText.set(`${trimmed} · Sinais (${response.targetSignLocale}): ${summaryGloss}`);

      this.avatarViewer()?.playSequence(queue);
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      this.via2Error.set(reason);
      this.subtitleText.set(`Não foi possível traduzir a frase: ${reason}`);
    } finally {
      this.via2IsTranslating.set(false);
    }
  }

  onAvatarStageStateChanged(state: AvatarStageState): void {
    this.avatarStageState.set(state);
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
    const cleaned = text.replace(/^Via\s+\d+\s*\([^)]+\):\s*/i, '').trim();
    this.subtitleText.set(cleaned || text);
  }

  onVia1SourceLocaleChanged(locale: Via1SourceSignLocale): void {
    this.via1SourceLocale.set(locale);
  }

  onVia1TargetLanguageChanged(language: Via1TargetSpokenLanguage): void {
    this.via1TargetLanguage.set(language);
  }

  onVia1PresetTriggered(tokens: readonly GlossToSentenceToken[]): void {
    if (tokens.length === 0) {
      return;
    }

    const playbackItems: TextToSignPlaybackItem[] = tokens.map((token) => ({
      conceptId: token.conceptId,
      gloss: token.gloss,
      isFingerspelling: false,
      fingerspellingWord: null,
      directionalVector: token.directionalVector,
      facialExpressionHint: token.facialExpressionHint,
      validationStatus: 'PENDENTE_VALIDACAO',
      usedRegionalFallback: false,
      clipUrl: `/api/clips/concepts/${token.conceptId.toLowerCase()}.glb`,
      letterClipUrls: [],
    }));

    const queue = expandPlaybackItemsToQueue(playbackItems, this.resolveApiBaseUrl(), 0.22);
    this.avatarViewer()?.playSequence(queue);
  }

  async startPipeline(): Promise<void> {
    if (this.isStreaming()) {
      return;
    }

    this.subtitleText.set('Conectando câmera e reconhecimento de sinais...');

    const apiBaseUrl = this.resolveApiBaseUrl();
    try {
      await this.signHub.connect(apiBaseUrl);
      this.apiHealth.set('ready');
    } catch {
      this.apiHealth.set('offline');
      this.subtitleText.set(
        `Não foi possível conectar ao serviço em ${apiBaseUrl}. Verifique se a API está ativa.`,
      );
      return;
    }

    this.initWorker();

    if (typeof navigator === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      this.subtitleText.set('Este navegador não oferece suporte à captura de câmera.');
      return;
    }

    try {
      this.mediaStream = await navigator.mediaDevices.getUserMedia({
        video: { width: { ideal: 640 }, height: { ideal: 480 }, frameRate: { ideal: 30 } },
        audio: false,
      });

      const video = this.videoRef()?.nativeElement;
      if (video) {
        video.srcObject = this.mediaStream;
        await video.play();
      }

      this.isStreaming.set(true);
      this.subtitleText.set('Câmera ativa. Faça um sinal para ver a tradução.');
      this.scheduleCaptureLoop();
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      this.subtitleText.set(`Não foi possível acessar a câmera: ${reason}`);
    }
  }

  stopPipeline(): void {
    if (this.captureTimerId !== null) {
      window.clearInterval(this.captureTimerId);
      this.captureTimerId = null;
    }

    if (this.mediaStream) {
      for (const track of this.mediaStream.getTracks()) {
        track.stop();
      }
      this.mediaStream = null;
    }

    const video = this.videoRef()?.nativeElement;
    if (video) {
      video.srcObject = null;
    }

    this.worker?.terminate();
    this.worker = null;
    this.workerReady = false;
    this.workerBusy = false;
    this.isStreaming.set(false);
    this.subtitleText.set('Câmera desligada.');
  }

  onAvatarFpsChanged(fps: number): void {
    this.avatarFps.set(fps);
  }

  private resolveApiBaseUrl(): string {
    return resolveSignBridgeApiBaseUrl();
  }

  private initWorker(): void {
    if (this.worker) {
      return;
    }

    const created = this.createWorker();
    if (!created) {
      this.workerStatus.set('Indisponível neste ambiente');
      return;
    }

    this.worker = created;
    this.workerStatus.set('Inicializando MediaPipe...');

    this.worker.onerror = (ev: ErrorEvent) => {
      this.ngZone.run(() => {
        this.workerStatus.set(`Erro no Worker: ${ev.message || 'falha de carregamento'}`);
        this.workerBusy = false;
      });
    };

    this.worker.onmessage = (event: MessageEvent<WorkerOutboundMessage>) => {
      this.ngZone.run(() => {
        const msg = event.data;
        if (msg.type === 'READY') {
          this.workerReady = true;
          this.workerStatus.set(`Pronto (${msg.delegate})`);
          return;
        }

        if (msg.type === 'INIT_ERROR') {
          this.workerStatus.set(`Erro na inicialização: ${msg.error}`);
          this.workerBusy = false;
          return;
        }

        if (msg.type === 'DETECT_ERROR') {
          this.workerBusy = false;
          return;
        }

        if (msg.type === 'RESULT') {
          this.recordWorkerFps();
          void this.forwardPayloadToHub(msg.payload);
        }
      });
    };

    this.worker.postMessage({ type: 'INIT' });
  }

  private scheduleCaptureLoop(): void {
    if (this.captureTimerId !== null) {
      return;
    }

    this.captureTimerId = window.setInterval(() => {
      this.captureAndDispatchFrame();
    }, 33);
  }

  private captureAndDispatchFrame(): void {
    if (!this.worker || !this.workerReady || this.workerBusy) {
      return;
    }

    const video = this.videoRef()?.nativeElement;
    if (!video || video.readyState < 2 || video.videoWidth === 0 || video.videoHeight === 0) {
      return;
    }

    if (typeof OffscreenCanvas === 'undefined') {
      return;
    }

    if (
      !this.captureCanvas ||
      this.captureCanvas.width !== video.videoWidth ||
      this.captureCanvas.height !== video.videoHeight
    ) {
      this.captureCanvas = new OffscreenCanvas(video.videoWidth, video.videoHeight);
      this.captureCtx = this.captureCanvas.getContext('2d');
    }

    if (!this.captureCtx || !this.captureCanvas) {
      return;
    }

    this.captureCtx.drawImage(video, 0, 0, this.captureCanvas.width, this.captureCanvas.height);
    const bitmap = this.captureCanvas.transferToImageBitmap();

    this.workerBusy = true;
    this.pendingSentAtMs = performance.now();
    this.worker.postMessage(
      {
        type: 'FRAME',
        bitmap,
        timestampMs: this.pendingSentAtMs,
        sessionId: this.sessionId,
        sourceLanguage: this.via1SourceLocale(),
        isMirrored: this.isMirrored(),
      },
      [bitmap],
    );
  }

  private async forwardPayloadToHub(payload: HolisticFramePayload): Promise<void> {
    this.totalWorkerResults++;
    const hubSentAtMs = performance.now();
    try {
      const echo = await this.signHub.echoFrame(payload);
      const hubRoundTripMs = performance.now() - hubSentAtMs;
      const fullPipelineMs = performance.now() - this.pendingSentAtMs;

      this.ngZone.run(() => {
        this.recordHubRtt(hubRoundTripMs);
        if (this.totalWorkerResults > 1) {
          this.recordE2eLatency(fullPipelineMs);
        }

        this.hasLeftHand.set(echo.hasLeftHand);
        const viewer = this.avatarViewer();
        if (viewer) {
          viewer.applyEcho(echo);
          this.framesReceivedByAvatar.set(viewer.framesReceived());
        }
      });

      this.signHub.sendHolisticFrame(payload, this.via1TargetLanguage());
    } catch {
      // Keep pipeline resilient if a single frame drops during reconnect
    } finally {
      this.workerBusy = false;
    }
  }

  private recordWorkerFps(): void {
    const now = performance.now();
    if (this.lastWorkerTickMs > 0) {
      this.workerIntervals.push(now - this.lastWorkerTickMs);
      if (this.workerIntervals.length > 30) {
        this.workerIntervals.shift();
      }
      this.workerFps.set(computeAverageFps(this.workerIntervals));
    }
    this.lastWorkerTickMs = now;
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
