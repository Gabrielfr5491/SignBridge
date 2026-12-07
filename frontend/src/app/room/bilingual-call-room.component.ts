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
import { AvatarViewerComponent } from '../avatar/avatar-viewer.component';
import { resolveSignBridgeApiBaseUrl } from '../config/api-base-url';
import { MedicalTriagePanelComponent } from '../medical/medical-triage-panel.component';
import { SpeechSynthesisService } from '../translation/speech-synthesis.service';
import { TextToSignPlaybackItem } from '../translation/text-to-sign.contracts';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import { BilingualRoomService } from './bilingual-room.service';
import {
  buildLiveFacialBlendshapes,
  RoomFacialPreset,
  RoomSignLocale,
  TargetAvatarCommand,
} from './room.contracts';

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
  imports: [AvatarViewerComponent, MedicalTriagePanelComponent],
  templateUrl: './bilingual-call-room.component.html',
  styleUrl: './bilingual-call-room.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class BilingualCallRoomComponent implements OnInit, OnDestroy {
  readonly roomService = inject(BilingualRoomService);
  private readonly speechSynthesis = inject(SpeechSynthesisService);
  private readonly captureService = inject(HolisticCaptureService);

  private readonly localVideoRef = viewChild<ElementRef<HTMLVideoElement>>('localVideo');
  private readonly remoteVideoRef = viewChild<ElementRef<HTMLVideoElement>>('remoteVideo');
  private readonly avatarViewer = viewChild(AvatarViewerComponent);
  private readonly captureSession = this.captureService.createSession();

  readonly apiBaseUrl = signal(resolveSignBridgeApiBaseUrl());
  readonly roomIdInput = signal(this.resolveQueryParam('room', 'sala-bilíngue-01'));
  readonly displayNameInput = signal(this.resolveQueryParam('name', 'Participante'));
  readonly selectedLocale = signal<RoomSignLocale>(this.resolveInitialLocale());

  readonly selectedConceptId = signal('VERB_HELP');
  readonly selectedDirection = signal('1S_TO_2S');
  readonly selectedExpression = signal<RoomFacialPreset>('question');
  readonly ttsEnabled = signal(false);
  readonly lgpdPrivacyMode = signal(false);
  readonly isHolisticActive = this.captureSession.isStreaming;
  readonly holisticWorkerFps = this.captureSession.workerFps;

  readonly subtitleText = signal(
    'Entre na sala bilíngue para traduzir sinais LIBRAS ↔ ASL em tempo real com avatar 3D.',
  );
  readonly pipPlayedCount = signal(0);
  readonly statusMessage = signal('Pronto para entrar na sala.');
  readonly isAvatarExpanded = signal(false);

  readonly isJoined = computed(() => this.roomService.connectionStatus() === 'connected');
  readonly roomStatusLabel = computed(() => {
    switch (this.roomService.connectionStatus()) {
      case 'connected':
        return 'Sala: Conectada';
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

  private localStream: MediaStream | null = null;
  private lastCommandId = '';
  private lastBlendshapeTimestamp = 0;

  constructor() {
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
      if (relay.faceBlendshapes.length > 0) {
        this.avatarViewer()?.applyLiveBlendshapes(relay.faceBlendshapes);
      }
    });
  }

  ngOnInit(): void {
    if (typeof window !== 'undefined') {
      const params = new URLSearchParams(window.location.search);
      if (params.get('autojoin') === '1') {
        void this.joinRoom();
      }
    }
  }

  ngOnDestroy(): void {
    this.stopLocalMedia();
    this.speechSynthesis.cancel();
    void this.roomService.disconnect();
  }

  onRoomIdInput(event: Event): void {
    this.roomIdInput.set((event.target as HTMLInputElement).value);
  }

  onDisplayNameInput(event: Event): void {
    this.displayNameInput.set((event.target as HTMLInputElement).value);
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
    this.roomService.setLgpdPrivacyMode(next);

    if (next) {
      const remoteEl = this.remoteVideoRef()?.nativeElement;
      if (remoteEl) {
        remoteEl.srcObject = null;
      }
      this.statusMessage.set(
        'Modo Privacidade LGPD ativo: nenhum vídeo facial P2P é transmitido (somente avatar 3D e 52 blendshapes).',
      );
    } else {
      this.statusMessage.set('Modo Privacidade LGPD desativado (chamada WebRTC P2P permitida).');
    }
  }

  toggleAvatarExpanded(): void {
    this.isAvatarExpanded.update((current) => !current);
    this.scheduleAvatarResize();
  }

  async joinRoom(): Promise<void> {
    try {
      this.statusMessage.set('Conectando à sala...');
      const joined = await this.roomService.joinRoom(
        this.apiBaseUrl(),
        this.roomIdInput(),
        this.displayNameInput(),
        this.selectedLocale(),
      );
      this.statusMessage.set(
        `Conectado à sala ${joined.roomId} (${joined.participants.length} participante(s)).`,
      );
      this.scheduleAvatarResize();
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      this.statusMessage.set(`Não foi possível entrar na sala: ${reason}`);
    }
  }

  private scheduleAvatarResize(): void {
    if (typeof requestAnimationFrame === 'function') {
      requestAnimationFrame(() => this.avatarViewer()?.refreshLayout());
    }
  }

  async leaveRoom(): Promise<void> {
    this.stopLocalMedia();
    await this.roomService.disconnect();
    this.statusMessage.set('Você saiu da sala bilíngue.');
  }

  async startWebRtcVideo(): Promise<void> {
    if (!this.isJoined()) {
      this.statusMessage.set('Ingresse na sala antes de iniciar o vídeo.');
      return;
    }

    if (typeof navigator !== 'undefined' && navigator.mediaDevices?.getUserMedia) {
      try {
        this.localStream = await navigator.mediaDevices.getUserMedia({
          video: { width: { ideal: 640 }, height: { ideal: 480 }, frameRate: { ideal: 30 } },
          audio: !this.lgpdPrivacyMode(),
        });
        const localEl = this.localVideoRef()?.nativeElement;
        if (localEl) {
          localEl.srcObject = this.localStream;
          await localEl.play().catch(() => undefined);
        }

        await this.captureSession.start({
          videoElement: localEl ?? null,
          existingStream: this.localStream,
          audio: false,
          sessionId: this.roomService.selfConnectionId() ?? 'room-local',
          getSourceLanguage: () => this.selectedLocale(),
          getIsMirrored: () => true,
          onFrame: (payload) => {
            this.roomService.sendRoomFrame(payload);
          },
        });
      } catch {
        this.statusMessage.set(
          'Câmera/microfone indisponível; negociando canal de dados/legendas sem mídia local.',
        );
      }
    }

    if (this.lgpdPrivacyMode()) {
      this.roomService.setLgpdPrivacyMode(true);
      this.statusMessage.set(
        'Modo Privacidade LGPD ativo: câmera processada localmente e apenas landmarks + 52 blendshapes transmitidos.',
      );
      return;
    }

    const firstPeer = this.peerTargets()[0]?.connectionId ?? null;
    await this.roomService.startWebRtcCall(
      firstPeer,
      this.localStream,
      this.remoteVideoRef()?.nativeElement ?? null,
    );
  }

  simulateTurnFailure(): void {
    this.roomService.markWebRtcDegraded(
      'Falha simulada no servidor TURN/ICE — modo degradado: legendas em tempo real + avatar 3D PiP ativos.',
    );
    this.statusMessage.set(
      'Degradação elegante ativada: canal WebRTC fechado, legendas e avatar 3D preservados.',
    );
  }

  async dispatchConceptSign(): Promise<void> {
    if (!this.isJoined()) {
      this.statusMessage.set('Entre na sala para sinalizar ao outro participante.');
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

  private handleIncomingAvatarCommand(cmd: TargetAvatarCommand): void {
    this.subtitleText.set(cmd.subtitleText);

    if (this.ttsEnabled()) {
      const spokenLang = cmd.targetLanguage.startsWith('ASL') ? 'en-US' : 'pt-BR';
      this.speechSynthesis.speak(cmd.subtitleText, spokenLang);
    }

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

    const viewer = this.avatarViewer();
    if (!viewer) {
      return;
    }

    if (cmd.faceBlendshapes.length > 0) {
      viewer.applyLiveBlendshapes(cmd.faceBlendshapes);
    }

    if (queue.length > 0) {
      viewer.playSequence(queue);
    }
  }

  private stopLocalMedia(): void {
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
