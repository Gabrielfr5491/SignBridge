import {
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
import { expandPlaybackItemsToQueue } from '../avatar/animation-queue.controller';
import { AvatarStageState, AvatarViewerComponent } from '../avatar/avatar-viewer.component';
import { resolveSignBridgeApiBaseUrl } from '../config/api-base-url';
import { ShellStatusService } from '../config/shell-status.service';
import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { computePercentile } from '../telemetry/telemetry.utils';
import { SignHubService } from '../transport/sign-hub.service';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import {
  GlossToSentenceToken,
  Via1SourceSignLocale,
  Via1TargetSpokenLanguage,
} from './gloss-to-sentence.contracts';
import { SpeechRecognitionService } from './speech-recognition.service';
import {
  TextToSignPlaybackItem,
  Via2SourceLanguage,
  Via2TargetSignLocale,
} from './text-to-sign.contracts';
import { TextToSignService } from './text-to-sign.service';
import { Via1PanelComponent } from './via1-panel.component';

export type TranslatorMode = 'text-to-sign' | 'sign-to-text';

@Component({
  selector: 'sb-translator-page',
  standalone: true,
  imports: [AvatarViewerComponent, Via1PanelComponent],
  templateUrl: './translator-page.component.html',
  styleUrl: './translator-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TranslatorPageComponent implements OnInit, OnDestroy {
  private readonly signHub = inject(SignHubService);
  private readonly captureService = inject(HolisticCaptureService);
  private readonly textToSign = inject(TextToSignService);
  private readonly shellStatus = inject(ShellStatusService);
  readonly speechRecognition = inject(SpeechRecognitionService);

  private readonly videoRef = viewChild<ElementRef<HTMLVideoElement>>('webcamVideo');
  private readonly avatarViewer = viewChild(AvatarViewerComponent);
  private readonly captureSession = this.captureService.createSession();

  readonly translatorMode = signal<TranslatorMode>('text-to-sign');
  readonly apiBaseUrl = signal(this.resolveApiBaseUrl());
  readonly latestVia1Update = this.signHub.latestTranslation;
  readonly via1SourceLocale = signal<Via1SourceSignLocale>('LIBRAS-BR');
  readonly via1TargetLanguage = signal<Via1TargetSpokenLanguage>('pt-BR');
  readonly workerStatus = this.captureSession.workerStatus;
  readonly workerFps = this.captureSession.workerFps;
  readonly isStreaming = this.captureSession.isStreaming;
  readonly avatarFps = signal(0);
  readonly lastRttMs = signal(0);
  readonly p50RttMs = signal(0);
  readonly p95RttMs = signal(0);
  readonly e2eP50Ms = signal(0);
  readonly e2eP95Ms = signal(0);
  readonly framesReceivedByAvatar = signal(0);
  readonly hasLeftHand = signal(false);
  readonly isMirrored = signal(true);
  readonly subtitleText = signal(
    'Digite ou dite uma frase para acompanhar a tradução em sinais e legenda.',
  );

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

  private pingTimerId: number | null = null;
  private readonly rttSamples: number[] = [];
  private readonly e2eSamples: number[] = [];
  private totalWorkerResults = 0;
  private readonly sessionId = `session-${Math.random().toString(36).slice(2, 10)}`;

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
    }
    if (params?.get('autostart') === '1') {
      this.translatorMode.set('sign-to-text');
      void this.startPipeline();
    }
  }

  ngOnDestroy(): void {
    this.speechRecognition.stop();
    this.stopPipeline();
    void this.signHub.disconnect();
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

      this.shellStatus.apiHealth.set('ready');
      this.via2Items.set(response.items);
      this.via2Engine.set(response.cacheHit ? `${response.engine} (cache)` : response.engine);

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
    this.shellStatus.avatarStageState.set(state);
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
    if (this.isStreaming()) {
      return;
    }

    this.subtitleText.set('Conectando câmera e reconhecimento de sinais...');

    const apiBaseUrl = this.resolveApiBaseUrl();
    try {
      await this.signHub.connect(apiBaseUrl);
      this.shellStatus.apiHealth.set('ready');
      await this.measureRttOnce();
      this.startPeriodicPing();
    } catch {
      this.shellStatus.apiHealth.set('offline');
      this.subtitleText.set(
        `Não foi possível conectar ao serviço em ${apiBaseUrl}. Verifique se a API está ativa.`,
      );
      return;
    }

    const started = await this.captureSession.start({
      videoElement: this.videoRef()?.nativeElement ?? null,
      audio: false,
      sessionId: this.sessionId,
      getSourceLanguage: () => this.via1SourceLocale(),
      getIsMirrored: () => this.isMirrored(),
      onFrame: (payload, capturedAtMs) => this.handleCapturedFrame(payload, capturedAtMs),
    });

    if (started) {
      this.subtitleText.set('Câmera ativa. Faça um sinal para ver a tradução.');
    } else {
      this.subtitleText.set(this.workerStatus());
    }
  }

  stopPipeline(): void {
    if (this.pingTimerId !== null) {
      window.clearInterval(this.pingTimerId);
      this.pingTimerId = null;
    }

    this.captureSession.stop(true);
    this.subtitleText.set('Câmera desligada.');
  }

  onAvatarFpsChanged(fps: number): void {
    this.avatarFps.set(fps);
  }

  private handleCapturedFrame(payload: HolisticFramePayload, capturedAtMs: number): void {
    this.totalWorkerResults++;
    const e2eMs = Math.max(0, performance.now() - capturedAtMs);

    this.hasLeftHand.set(payload.leftHandWorldLandmarks.length >= 63);
    const viewer = this.avatarViewer();
    if (viewer) {
      viewer.applyLocalHolisticFrame(payload);
      this.framesReceivedByAvatar.set(viewer.framesReceived());
    }

    if (this.totalWorkerResults > 1) {
      this.recordE2eLatency(e2eMs);
    }

    // Stream fire-and-forget at 30 FPS without blocking MediaPipe or echoing payloads back.
    this.signHub.sendHolisticFrame(payload, this.via1TargetLanguage());
  }

  private startPeriodicPing(): void {
    if (this.pingTimerId !== null) {
      return;
    }

    this.pingTimerId = window.setInterval(() => {
      void this.measureRttOnce();
    }, 2500);
  }

  private async measureRttOnce(): Promise<void> {
    try {
      const rttMs = await this.signHub.ping();
      this.recordHubRtt(rttMs);
    } catch {
      // Ignore transient ping failure during reconnects
    }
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
