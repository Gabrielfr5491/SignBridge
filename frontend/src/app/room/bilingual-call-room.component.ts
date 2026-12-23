import { WorkspaceHeadingComponent } from '../workspace-heading';
import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  OnDestroy,
  HostListener,
  signal,
  untracked,
  viewChild,
} from '@angular/core';
import { expandPlaybackItemsToQueue } from '../avatar/animation-queue.controller';
import { AvatarSignsCreditComponent } from '../avatar/avatar-signs-credit.component';
import { AvatarViewerComponent } from '../avatar/avatar-viewer.component';
import { resolveSignBridgeApiBaseUrl } from '../config/api-base-url';
import { ShellStatusService } from '../config/shell-status.service';
import { MedicalTriagePanelComponent } from '../medical/medical-triage-panel.component';
import { SpeechRecognitionService } from '../translation/speech-recognition.service';
import { SpeechSynthesisService } from '../translation/speech-synthesis.service';
import { TextToSignPlaybackItem } from '../translation/text-to-sign.contracts';
import {
  reasonNotSigned,
  SIGNBRIDGE_FETCH_FN,
  SignSequence,
  TextToSignService,
} from '../translation/text-to-sign.service';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import { AvatarInterpreter } from './avatar-interpreter';
import { BilingualRoomService } from './bilingual-room.service';
import {
  buildLiveFacialBlendshapes,
  RoomChatMessage,
  RoomFacialPreset,
  RoomSignLocale,
  SigningState,
  TargetAvatarCommand,
} from './room.contracts';
import { RoomChatComponent } from './room-chat.component';
import { RoomSigningComponent } from './room-signing.component';
import { RoomVoice } from './room-voice';
import { SigningProgress } from './signing-progress';

export interface RoomConceptOption {
  conceptId: string;
  label: string;
}

export const ROOM_CONCEPT_OPTIONS: readonly RoomConceptOption[] = [
  { conceptId: 'VERB_HELP', label: 'VERB_HELP (AJUDAR / HELP)' },
  { conceptId: 'NOUN_WATER', label: 'NOUN_WATER (ÁGUA / WATER)' },
  { conceptId: 'VERB_WANT', label: 'VERB_WANT (QUERER / WANT)' },
  { conceptId: 'SYMPTOM_PAIN', label: 'SYMPTOM_PAIN (DOR / PAIN)' },
  { conceptId: 'NOUN_DOCTOR', label: 'NOUN_DOCTOR (MÉDICO / DOCTOR)' },
  { conceptId: 'NOUN_HOSPITAL', label: 'NOUN_HOSPITAL (HOSPITAL)' },
  { conceptId: 'URGENCY_EMERGENCY', label: 'URGENCY_EMERGENCY (EMERGÊNCIA / EMERGENCY)' },
  { conceptId: 'GREETING_HELLO', label: 'GREETING_HELLO (OLÁ / HELLO)' },
];

@Component({
  selector: 'sb-bilingual-call-room',
  standalone: true,
  imports: [
    WorkspaceHeadingComponent,
    AvatarSignsCreditComponent,
    AvatarViewerComponent,
    MedicalTriagePanelComponent,
    RoomChatComponent,
    RoomSigningComponent,
  ],
  templateUrl: './bilingual-call-room.component.html',
  styleUrl: './bilingual-call-room.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BilingualCallRoomComponent implements OnDestroy {
  readonly roomService = inject(BilingualRoomService);
  private readonly shellStatus = inject(ShellStatusService);
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);
  private readonly speechSynthesis = inject(SpeechSynthesisService);
  private readonly speechRecognition = inject(SpeechRecognitionService);
  private readonly captureService = inject(HolisticCaptureService);
  private readonly textToSign = inject(TextToSignService);

  private readonly lobbyVideoRef = viewChild<ElementRef<HTMLVideoElement>>('lobbyVideo');
  private readonly localVideoRef = viewChild<ElementRef<HTMLVideoElement>>('localVideo');
  private readonly remoteVideoRef = viewChild<ElementRef<HTMLVideoElement>>('remoteVideo');
  private readonly avatarFrameRef = viewChild<ElementRef<HTMLElement>>('avatarFrame');
  private readonly captionRef = viewChild<ElementRef<HTMLElement>>('caption');
  readonly avatarViewer = viewChild(AvatarViewerComponent);
  readonly interpreter = new AvatarInterpreter(this.avatarViewer);
  private readonly captureSession = this.captureService.createSession();

  readonly apiBaseUrl = signal(resolveSignBridgeApiBaseUrl());
  readonly roomIdInput = signal(this.resolveQueryParam('room', this.createRoomCode()));
  readonly displayNameInput = signal(this.resolveQueryParam('name', 'Participante'));
  readonly selectedLocale = signal<RoomSignLocale>(this.resolveInitialLocale());

  readonly selectedConceptId = signal('VERB_HELP');
  readonly selectedDirection = signal('1S_TO_2S');
  readonly selectedExpression = signal<RoomFacialPreset>('question');
  readonly ttsEnabled = signal(false);
  readonly lgpdPrivacyMode = signal(false);
  readonly isHolisticActive = this.captureSession.isStreaming;
  readonly holisticWorkerFps = this.captureSession.workerFps;

  /** The privacy mode promises that no voice leaves this device, and the browser may send it to be written down. */
  readonly canSpeak = computed(
    () => this.speechRecognition.isSupported() && !this.lgpdPrivacyMode(),
  );
  readonly voice = new RoomVoice(
    this.speechRecognition,
    this.speechSynthesis,
    () => (this.selectedLocale().startsWith('ASL') ? 'en-US' : 'pt-BR'),
    (sentence) => void this.sendSpoken(sentence),
  );

  readonly isLobbyCameraActive = signal(false);
  readonly isLobbyCameraPending = signal(false);
  readonly isLocalVideoPending = signal(false);
  readonly isLocalVideoActive = signal(false);
  readonly startCameraOnJoin = signal(false);
  readonly captionLarge = signal(false);
  readonly localVideoHidden = signal(false);
  readonly isBrowserOffline = signal(
    typeof navigator !== 'undefined' && navigator.onLine === false,
  );
  readonly hasEntered = signal(false);
  readonly isJoining = signal(false);
  readonly isSendingChat = signal(false);
  readonly inviteFeedback = signal('');
  readonly inviteUrl = computed(() => {
    const code = (this.roomService.roomId() ?? this.roomIdInput()).trim();
    if (typeof window === 'undefined' || !code) return '';
    const url = new URL(window.location.href);
    url.search = '';
    url.hash = '';
    url.searchParams.set('room', code);
    return url.toString();
  });
  readonly lobbyCameraStatus = signal('Prévia da câmera desligada');
  readonly isTranslatorDown = signal(false);
  /** The camera sees this person signing in Libras, and the signs become text before they leave. */
  readonly isReadingLibras = computed(
    () =>
      this.isLocalVideoActive() &&
      !this.isTranslatorDown() &&
      this.selectedLocale().startsWith('LIBRAS'),
  );
  readonly chatDraft = signal('');
  readonly allChatMessages = computed<readonly RoomChatMessage[]>(() => {
    const serviceMessages = this.roomService.chatMessages?.() ?? [];
    return serviceMessages;
  });

  readonly captionSpeaker = signal('Sistema');
  readonly captionOrigin = signal('Sistema');
  readonly subtitleText = signal(
    'Entre na sala (Beta) para testar chamadas com legendas e Avatar de sinais.',
  );
  readonly pipPlayedCount = signal(0);
  readonly statusMessage = signal('Pronto para entrar na sala.');
  readonly isAvatarExpanded = signal(false);

  readonly showsRemoteVideo = computed(
    () => this.roomService.hasRemoteVideo() && !this.lgpdPrivacyMode(),
  );
  readonly isJoined = computed(() => this.roomService.connectionStatus() === 'connected');
  readonly apiHealth = this.shellStatus.apiHealth;
  readonly isJoinServiceOffline = computed(
    () => this.isBrowserOffline() || this.apiHealth() === 'offline',
  );
  readonly isCheckingService = signal(false);
  readonly roomStatusLabel = computed(() => {
    if (this.isBrowserOffline()) return 'Sem conexão com a internet';
    switch (this.roomService.connectionStatus()) {
      case 'connected':
        return this.peerTargets().length ? 'Sala conectada' : 'Aguardando outra pessoa';
      case 'connecting':
        return 'Sala: Conectando...';
      case 'reconnecting':
        return 'Sala: Reconectando...';
      case 'error':
        return 'Sala: Erro de conexão';
      default:
        return 'Sala: Desconectada';
    }
  });
  readonly peerTargets = computed(() => {
    const selfId = this.roomService.selfConnectionId();
    return this.roomService.participants().filter((p) => p.connectionId !== selfId);
  });

  /** What the avatar of the other person is doing with what this person says. */
  readonly progress = new SigningProgress({
    messages: this.allChatMessages,
    states: () => this.roomService.signingStates(),
    self: () => this.roomService.selfConnectionId(),
    other: () => this.peerTargets()[0]?.connectionId,
    whyNot: async (message) => {
      const locale = this.peerTargets()[0].locale as RoomSignLocale;
      const signs = await this.signsOf(message, locale);
      return signs.queue.length
        ? 'O avatar não está em uso no aparelho da outra pessoa.'
        : reasonNotSigned(signs);
    },
  });

  private destroyed = false;
  private lobbyAttempt = 0;
  private mediaAttempt = 0;
  private joinAttempt = 0;
  private lobbyStream: MediaStream | null = null;
  private localStream: MediaStream | null = null;
  private lastCommandId = '';
  private lastBlendshapeTimestamp = 0;
  private lastChatMessageId = '';

  constructor() {
    effect(() => {
      const status = this.roomService.connectionStatus();
      if (
        this.hasEntered() &&
        (status === 'reconnecting' || status === 'error' || status === 'disconnected')
      ) {
        untracked(() => {
          this.voice.turnOff();
          if (this.isLocalVideoActive() || this.isLocalVideoPending()) this.stopLocalMedia();
        });
      }
    });

    effect(() => {
      const cmd = this.roomService.latestAvatarCommand();
      if (!cmd || cmd.commandId === this.lastCommandId) {
        return;
      }
      this.lastCommandId = cmd.commandId;
      this.handleIncomingAvatarCommand(cmd);
    });

    effect(() => {
      const relay = this.roomService.latestLiveBlendshapes();
      if (!relay || relay.timestampMs === this.lastBlendshapeTimestamp) {
        return;
      }
      this.lastBlendshapeTimestamp = relay.timestampMs;
      if (relay.faceBlendshapes.length > 0 && !this.isTranslatorDown()) {
        this.avatarViewer()?.applyLiveBlendshapes(relay.faceBlendshapes);
      }
    });

    effect(() => {
      const messages = this.allChatMessages();
      const known = messages.findIndex((message) => message.messageId === this.lastChatMessageId);
      const latest = messages[messages.length - 1];
      if (!latest || known === messages.length - 1) {
        return;
      }
      this.lastChatMessageId = latest.messageId;
      this.captionSpeaker.set(latest.senderName);
      this.captionOrigin.set(latest.originLabel);
      this.subtitleText.set(latest.text);
      untracked(() => {
        const received = messages
          .slice(known + 1)
          .filter((message) => message.senderId !== this.roomService.selfConnectionId());
        if (received.length) this.showWhatWasSaid();
        this.readAloud(received);
        this.sign(received);
      });
    });
  }

  @HostListener('window:offline')
  onBrowserOffline(): void {
    this.isBrowserOffline.set(true);
    if (this.hasEntered()) this.stopLocalMedia();
  }

  @HostListener('window:online')
  onBrowserOnline(): void {
    this.isBrowserOffline.set(false);
    if (this.isJoinServiceOffline()) void this.recheckJoinService();
  }

  ngOnDestroy(): void {
    this.destroyed = true;
    this.joinAttempt++;
    this.stopLobbyCamera();
    this.stopLocalMedia();
    void this.roomService.disconnect();
  }

  onRoomIdInput(event: Event): void {
    this.roomIdInput.set((event.target as HTMLInputElement).value);
    this.inviteFeedback.set('');
  }

  onDisplayNameInput(event: Event): void {
    this.displayNameInput.set((event.target as HTMLInputElement).value);
  }

  async toggleLobbyCamera(): Promise<void> {
    if (this.isLobbyCameraActive() || this.isLobbyCameraPending()) {
      this.stopLobbyCamera();
      return;
    }
    if (typeof navigator === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      this.lobbyCameraStatus.set(
        'Câmera indisponível neste navegador. Você pode entrar sem vídeo.',
      );
      return;
    }
    const attempt = ++this.lobbyAttempt;
    this.isLobbyCameraPending.set(true);
    this.lobbyCameraStatus.set('Aguardando permissão da câmera…');
    try {
      const stream = await navigator.mediaDevices.getUserMedia({
        video: { width: { ideal: 640 }, height: { ideal: 480 } },
        audio: false,
      });
      if (this.destroyed || attempt !== this.lobbyAttempt) {
        stream.getTracks().forEach((track) => track.stop());
        return;
      }
      this.lobbyStream = stream;
      stream.getVideoTracks().forEach((track) =>
        track.addEventListener(
          'ended',
          () => {
            if (this.lobbyStream === stream) {
              this.stopLobbyCamera();
              this.lobbyCameraStatus.set(
                'A prévia foi interrompida. Teste de novo ou entre sem vídeo.',
              );
            }
          },
          { once: true },
        ),
      );
      const el = this.lobbyVideoRef()?.nativeElement;
      if (el) {
        el.srcObject = stream;
        void el.play().catch(() => undefined);
      }
      this.isLobbyCameraActive.set(true);
      this.lobbyCameraStatus.set('Prévia ativa. Enquadre mãos, rosto e tronco.');
    } catch (error) {
      if (attempt === this.lobbyAttempt && !this.destroyed) {
        this.lobbyCameraStatus.set(this.cameraError(error));
      }
    } finally {
      if (attempt === this.lobbyAttempt) this.isLobbyCameraPending.set(false);
    }
  }

  async copyInvite(link: boolean): Promise<void> {
    const value = link
      ? this.inviteUrl()
      : (this.roomService.roomId() ?? this.roomIdInput()).trim();
    if (!value) return;
    try {
      await navigator.clipboard.writeText(value);
      this.inviteFeedback.set(link ? 'Link copiado.' : 'Código copiado.');
    } catch {
      this.inviteFeedback.set(
        'Não foi possível copiar. Selecione o código ou o link e copie manualmente.',
      );
    }
  }

  private cameraError(error: unknown): string {
    const name = error instanceof Error ? error.name : '';
    switch (name) {
      case 'NotAllowedError':
      case 'SecurityError':
        return 'O navegador não autorizou a câmera. Revise a permissão do site ou continue sem vídeo.';
      case 'NotFoundError':
        return 'Nenhuma câmera foi encontrada. Você ainda pode entrar e usar o chat.';
      case 'NotReadableError':
        return 'A câmera está ocupada ou inacessível. Feche outros aplicativos e tente novamente.';
      default:
        return 'Não foi possível abrir a câmera. Tente novamente ou continue sem vídeo.';
    }
  }

  async onLocaleChange(event: Event): Promise<void> {
    const value = (event.target as HTMLSelectElement).value as RoomSignLocale;
    this.selectedLocale.set(value);
    if (this.isJoined()) {
      await this.roomService.updateLocale(value);
      this.statusMessage.set(`Idioma/região atualizado para ${value}.`);
    }
  }

  onConceptChange(event: Event): void {
    this.selectedConceptId.set((event.target as HTMLSelectElement).value);
  }

  onDirectionChange(event: Event): void {
    this.selectedDirection.set((event.target as HTMLSelectElement).value);
  }

  onExpressionChange(event: Event): void {
    this.selectedExpression.set((event.target as HTMLSelectElement).value as RoomFacialPreset);
  }

  toggleTts(): void {
    const next = !this.ttsEnabled();
    this.ttsEnabled.set(next);
    this.speechSynthesis.setEnabled(next);
  }

  toggleLgpdPrivacyMode(): void {
    const next = !this.lgpdPrivacyMode();
    this.lgpdPrivacyMode.set(next);
    this.stopLocalMedia();
    this.voice.turnOff();
    this.roomService.setLgpdPrivacyMode(next);

    if (next) {
      const remoteEl = this.remoteVideoRef()?.nativeElement;
      if (remoteEl) {
        remoteEl.srcObject = null;
      }
      this.statusMessage.set(
        'Modo LGPD ativado. A câmera foi desligada. Se iniciar o avatar, apenas dados de movimento são compartilhados, não vídeo ou microfone.',
      );
    } else {
      this.statusMessage.set('Modo Privacidade LGPD desativado (chamada WebRTC P2P permitida).');
    }
  }

  toggleAvatarExpanded(): void {
    this.isAvatarExpanded.update((current) => !current);
    this.scheduleAvatarResize();
  }

  async recheckJoinService(): Promise<void> {
    if (this.isCheckingService()) {
      return;
    }
    this.isCheckingService.set(true);
    try {
      const normalized = this.apiBaseUrl().replace(/\/+$/, '');
      const res = await this.fetchFn(`${normalized}/health`, { method: 'GET' });
      this.shellStatus.apiHealth.set(res.ok ? 'ready' : 'offline');
      if (res.ok) {
        this.statusMessage.set('Serviço de entrada disponível. Você já pode entrar na sala.');
      }
    } catch {
      this.shellStatus.apiHealth.set('offline');
    } finally {
      this.isCheckingService.set(false);
    }
  }

  async joinRoom(withVideo = this.startCameraOnJoin()): Promise<void> {
    if (this.isJoining() || this.roomService.connectionStatus() === 'reconnecting') return;
    const code = this.roomIdInput().trim();
    const name = this.displayNameInput().trim();
    if (!code || !name) {
      this.statusMessage.set('Preencha seu nome e o código da sala.');
      return;
    }
    if (this.isJoinServiceOffline()) {
      this.statusMessage.set(
        'Serviço de entrada indisponível. Seus dados continuam no formulário.',
      );
      return;
    }

    const attempt = ++this.joinAttempt;
    this.isJoining.set(true);
    try {
      this.stopLobbyCamera();
      this.statusMessage.set('Conectando à sala…');
      const joined = await this.roomService.joinRoom(
        this.apiBaseUrl(),
        code,
        name,
        this.selectedLocale(),
      );
      if (this.destroyed || attempt !== this.joinAttempt) return;
      this.shellStatus.apiHealth.set('ready');
      this.hasEntered.set(true);
      this.isTranslatorDown.set(false);
      this.statusMessage.set(`Conectado à sala ${joined.roomId}.`);
      this.captionSpeaker.set('Sistema');
      this.captionOrigin.set('Sistema');
      this.subtitleText.set('O que cada pessoa escrever ou sinalizar aparece aqui.');
      this.scheduleAvatarResize();
      if (withVideo) await this.startWebRtcVideo();
    } catch (error) {
      if (this.destroyed || attempt !== this.joinAttempt) return;
      this.statusMessage.set(
        'Não foi possível entrar. Confira a conexão ou o código e tente novamente. Seus dados foram mantidos.',
      );
      const reason = error instanceof Error ? error.message : '';
      if (/failed to fetch|networkerror|network request|internet/i.test(reason)) {
        this.shellStatus.apiHealth.set('offline');
      }
    } finally {
      if (attempt === this.joinAttempt) this.isJoining.set(false);
    }
  }

  cancelJoin(): void {
    this.joinAttempt++;
    this.isJoining.set(false);
    this.stopLobbyCamera();
    this.stopLocalMedia();
    void this.roomService.disconnect();
    this.statusMessage.set('Entrada cancelada. Seus dados foram mantidos.');
  }

  private scheduleAvatarResize(): void {
    if (typeof requestAnimationFrame === 'function') {
      requestAnimationFrame(() => {
        if (!this.destroyed) this.avatarViewer()?.refreshLayout();
      });
    }
  }

  async leaveRoom(): Promise<void> {
    this.joinAttempt++;
    this.isJoining.set(false);
    this.hasEntered.set(false);
    this.stopLocalMedia();
    this.interpreter.clear();
    this.voice.clear();
    await this.roomService.disconnect();
    this.isTranslatorDown.set(false);
    this.statusMessage.set('Você saiu da sala bilíngue.');
  }

  async startWebRtcVideo(): Promise<void> {
    if (this.isLocalVideoPending() || this.isLocalVideoActive()) {
      this.stopLocalMedia();
      this.statusMessage.set('Câmera e microfone desligados. O chat continua disponível.');
      return;
    }
    if (!this.isJoined() || this.isBrowserOffline()) {
      this.statusMessage.set('Conecte-se à sala antes de iniciar o vídeo.');
      return;
    }
    if (typeof navigator === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      this.statusMessage.set('Câmera indisponível neste navegador. Use o chat de texto.');
      return;
    }
    const attempt = ++this.mediaAttempt;
    this.isLocalVideoPending.set(true);
    try {
      const stream = await navigator.mediaDevices.getUserMedia({
        video: { width: { ideal: 640 }, height: { ideal: 480 }, frameRate: { ideal: 30 } },
        audio: !this.lgpdPrivacyMode(),
      });
      if (this.destroyed || attempt !== this.mediaAttempt || !this.isJoined()) {
        stream.getTracks().forEach((track) => track.stop());
        return;
      }
      this.localStream = stream;
      this.isLocalVideoActive.set(true);
      stream.getVideoTracks().forEach((track) =>
        track.addEventListener(
          'ended',
          () => {
            if (this.localStream === stream) {
              this.stopLocalMedia();
              this.statusMessage.set(
                'Sua câmera foi interrompida. Você pode reativá-la ou continuar por texto.',
              );
            }
          },
          { once: true },
        ),
      );
      const localEl = this.localVideoRef()?.nativeElement;
      if (localEl) {
        localEl.srcObject = stream;
        void localEl.play().catch(() => undefined);
      }
      const capture = this.captureSession.start({
        videoElement: localEl ?? null,
        existingStream: stream,
        audio: false,
        // The clock of the camera starts again each time, so the server must not go on from the last one.
        sessionId: `${this.roomService.selfConnectionId() ?? 'room'}:${attempt}`,
        getSourceLanguage: () => this.selectedLocale(),
        getIsMirrored: () => true,
        onFrame: (payload) => {
          if (attempt === this.mediaAttempt && this.isJoined() && !this.isTranslatorDown()) {
            this.roomService.sendRoomFrame(payload);
          }
        },
      });
      void capture.catch(() => {
        if (attempt === this.mediaAttempt && !this.destroyed) {
          this.statusMessage.set('A tradução pela câmera não iniciou. O chat continua disponível.');
        }
      });
      if (!this.lgpdPrivacyMode()) {
        await this.roomService.startWebRtcCall(
          this.peerTargets()[0]?.connectionId ?? null,
          stream,
          this.remoteVideoRef()?.nativeElement ?? null,
        );
      }
    } catch (error) {
      if (attempt === this.mediaAttempt && !this.destroyed) {
        this.stopLocalMedia();
        this.statusMessage.set(this.cameraError(error));
      }
    } finally {
      if (attempt === this.mediaAttempt) this.isLocalVideoPending.set(false);
    }
  }

  simulateTurnFailure(): void {
    this.roomService.markWebRtcDegraded(
      'Falha simulada no servidor TURN/ICE — modo degradado: legendas em tempo real + Avatar de sinais ativos.',
    );
    this.statusMessage.set(
      'Degradação elegante ativada: canal WebRTC fechado, legendas, chat e Avatar de sinais preservados.',
    );
  }

  simulateTranslatorDown(): void {
    this.isTranslatorDown.set(true);
    this.interpreter.clear();
    this.statusMessage.set(
      'Tradutor automático indisponível. Vídeo e chat de texto continuam ativos como alternativa.',
    );
  }

  restoreTranslator(): void {
    this.isTranslatorDown.set(false);
    this.statusMessage.set('Tradutor automático restabelecido na sala.');
  }

  async sendVisualShortcut(phrase: string): Promise<void> {
    await this.sendMessageInternal(phrase, 'quick-cue');
  }

  async sendChatSubmit(event: Event): Promise<void> {
    event.preventDefault();
    const text = this.chatDraft().trim();
    if (!text) {
      return;
    }
    if (this.isSendingChat()) return;
    this.isSendingChat.set(true);
    try {
      const sent = await this.sendMessageInternal(text, 'chat');
      if (sent && this.chatDraft().trim() === text) this.chatDraft.set('');
    } finally {
      this.isSendingChat.set(false);
    }
  }

  async dispatchConceptSign(): Promise<void> {
    if (!this.isJoined() || this.isTranslatorDown()) {
      this.statusMessage.set(
        this.isTranslatorDown()
          ? 'Tradutor indisponível — use o chat de texto ou atalhos visuais.'
          : 'Entre na sala para sinalizar ao outro participante.',
      );
      return;
    }

    const blendshapes = buildLiveFacialBlendshapes(this.selectedExpression());
    await this.roomService.sendConceptSign({
      roomId: this.roomService.roomId() ?? this.roomIdInput(),
      conceptId: this.selectedConceptId(),
      sourceLocale: this.selectedLocale(),
      directionalVector: this.selectedDirection(),
      faceBlendshapes: blendshapes,
    });
    this.statusMessage.set(`Sinal ${this.selectedConceptId()} enviado com 52 blendshapes.`);
  }

  dispatchLiveBlendshapes(): void {
    const weights = buildLiveFacialBlendshapes(this.selectedExpression());
    this.roomService.sendLiveBlendshapes(weights);
    this.avatarViewer()?.applyLiveBlendshapes(weights);
    this.statusMessage.set('52 blendshapes numéricos transmitidos sem vídeo facial (LGPD).');
  }

  onPipPlayedCountChanged(count: number): void {
    this.pipPlayedCount.set(count);
  }

  private async sendSpoken(sentence: string): Promise<void> {
    if (await this.sendMessageInternal(sentence, 'spoken')) return;
    this.chatDraft.update((draft) => [draft.trim(), sentence].filter(Boolean).join(' '));
  }

  private async sendMessageInternal(
    text: string,
    kind: 'chat' | 'quick-cue' | 'spoken',
  ): Promise<boolean> {
    const clean = text.trim();
    if (!clean) return false;
    if (!this.isJoined() || this.isBrowserOffline()) {
      this.statusMessage.set('Sem conexão com a sala. A mensagem não foi enviada.');
      return false;
    }
    try {
      await this.roomService.sendRoomMessage(clean, kind);
      return true;
    } catch {
      this.statusMessage.set(
        'Não foi possível enviar. Seu texto continua no campo; tente novamente ao reconectar.',
      );
      return false;
    }
  }

  /** Nobody should have to look for what the other person said, but a page that moves disturbs whoever is writing. */
  private showWhatWasSaid(): void {
    if (document.activeElement?.matches('input:not([type=checkbox]), select, textarea')) return;
    for (const part of [this.avatarFrameRef(), this.captionRef()]) {
      part?.nativeElement.scrollIntoView?.({ block: 'nearest' });
    }
  }

  /** The camera writes for whoever reads, but a person writes in their own language. */
  private languageOf({ kind, senderId }: RoomChatMessage): 'pt-BR' | 'en-US' {
    const sender = this.roomService.participants().find((p) => p.connectionId === senderId);
    const locale = kind === 'signed' ? this.selectedLocale() : sender?.locale;
    return locale?.startsWith('ASL') ? 'en-US' : 'pt-BR';
  }

  private readAloud(messages: readonly RoomChatMessage[]): void {
    for (const message of messages) this.voice.read(message.text, this.languageOf(message));
  }

  private signsOf(
    message: RoomChatMessage,
    targetSignLocale: RoomSignLocale,
    stop?: AbortSignal,
  ): Promise<SignSequence> {
    return this.textToSign.sequence(
      this.apiBaseUrl(),
      { text: message.text, sourceLanguage: this.languageOf(message), targetSignLocale },
      stop,
    );
  }

  /** What the camera read was already seen in signs, on video or as commands for the avatar. */
  private sign(messages: readonly RoomChatMessage[]): void {
    for (const message of messages) {
      if (message.kind === 'signed') continue;
      const report = (state: SigningState) =>
        this.roomService.reportSigning(message.messageId, state);
      if (this.isTranslatorDown()) {
        report('text-only');
        continue;
      }
      this.interpreter.add({
        text: message.text,
        signs: async (stop) => (await this.signsOf(message, this.selectedLocale(), stop)).queue,
        report,
      });
    }
  }

  private handleIncomingAvatarCommand(cmd: TargetAvatarCommand): void {
    if (this.isTranslatorDown()) {
      return;
    }

    this.captionSpeaker.set(cmd.senderName?.trim() || 'Outro participante');
    this.captionOrigin.set(cmd.originLabel === 'Original' ? 'Original' : 'Tradução automática');
    this.subtitleText.set(cmd.subtitleText);
    this.voice.read(cmd.subtitleText, cmd.targetLanguage.startsWith('ASL') ? 'en-US' : 'pt-BR');

    const playbackItem: TextToSignPlaybackItem = {
      conceptId: cmd.conceptId,
      gloss: cmd.subtitleText,
      isFingerspelling: !cmd.animationClipUrl && Boolean(cmd.fingerspellingFallback),
      fingerspellingWord: cmd.fingerspellingFallback ?? null,
      directionalVector: cmd.directionalVector ?? 'NONE',
      facialExpressionHint: 'NEUTRAL',
      validationStatus: 'PENDENTE_VALIDACAO',
      usedRegionalFallback: false,
      clipUrl: cmd.animationClipUrl ?? null,
      letterClipUrls: [],
    };

    const queue = expandPlaybackItemsToQueue(
      [playbackItem],
      this.apiBaseUrl(),
      cmd.crossFadeSeconds || 0.22,
      cmd.targetLanguage,
    ).map((item) => ({
      ...item,
      liveBlendshapes: cmd.faceBlendshapes,
    }));

    if (cmd.faceBlendshapes.length > 0) {
      this.avatarViewer()?.applyLiveBlendshapes(cmd.faceBlendshapes);
    }

    this.interpreter.add({ text: cmd.subtitleText, signs: async () => queue });
  }

  private stopLobbyCamera(): void {
    this.lobbyAttempt++;
    this.isLobbyCameraPending.set(false);
    if (this.lobbyStream) {
      for (const track of this.lobbyStream.getTracks()) {
        track.stop();
      }
      this.lobbyStream = null;
    }
    const el = this.lobbyVideoRef()?.nativeElement;
    if (el) {
      el.srcObject = null;
    }
    this.isLobbyCameraActive.set(false);
    this.lobbyCameraStatus.set('Prévia da câmera desligada');
  }

  private stopLocalMedia(): void {
    this.mediaAttempt++;
    this.isLocalVideoPending.set(false);
    this.isLocalVideoActive.set(false);
    this.roomService.stopWebRtcVideo?.();
    this.captureSession.stop(false);
    if (this.localStream) {
      for (const track of this.localStream.getTracks()) {
        track.stop();
      }
      this.localStream = null;
    }
    const localEl = this.localVideoRef()?.nativeElement;
    if (localEl) {
      localEl.srcObject = null;
    }
  }

  private createRoomCode(): string {
    if (typeof crypto !== 'undefined' && crypto.getRandomValues) {
      return (
        'sala-' +
        Array.from(crypto.getRandomValues(new Uint8Array(5)), (value) =>
          value.toString(16).padStart(2, '0'),
        ).join('')
      );
    }
    return 'sala-' + Math.random().toString(36).slice(2, 12);
  }

  private resolveQueryParam(name: string, fallback: string): string {
    if (typeof window === 'undefined') {
      return fallback;
    }
    return new URLSearchParams(window.location.search).get(name) ?? fallback;
  }

  private resolveInitialLocale(): RoomSignLocale {
    const raw = this.resolveQueryParam('locale', 'LIBRAS-BR').toUpperCase();
    if (raw === 'ASL-US' || raw === 'LIBRAS-BA' || raw === 'LIBRAS-SP' || raw === 'LIBRAS-BR') {
      return raw;
    }
    return 'LIBRAS-BR';
  }

  readonly conceptOptions = ROOM_CONCEPT_OPTIONS;
}
