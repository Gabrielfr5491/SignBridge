import { computed, inject, Injectable, InjectionToken, NgZone, signal } from '@angular/core';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { MessagePackHubProtocol } from '@microsoft/signalr-protocol-msgpack';
import { HolisticFramePayload, UnifiedTranslationResult } from '../contracts/holistic.contracts';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import { CameraRecognitionStatusUpdate, SignReading } from '../transport/sign-reading';
import {
  computeBlendshapePeak,
  DirectConceptSignRequest,
  IceConfigResponse,
  LiveBlendshapesRelay,
  RoomConnectionStatus,
  RoomChatMessage,
  RoomJoined,
  RoomParticipant,
  RoomSignLocale,
  RoomTriageAlert,
  SigningReport,
  SigningState,
  TargetAvatarCommand,
  WebRtcCallState,
  WebRtcSignal,
} from './room.contracts';
import { SignedMessage } from './signed-message';

export type RtcPeerConnectionFactory = (config: RTCConfiguration) => RTCPeerConnection | null;

export const SIGNBRIDGE_RTC_FACTORY = new InjectionToken<RtcPeerConnectionFactory>(
  'SIGNBRIDGE_RTC_FACTORY',
  {
    providedIn: 'root',
    factory: () => (config: RTCConfiguration) => {
      if (typeof RTCPeerConnection !== 'function') {
        return null;
      }
      return new RTCPeerConnection(config);
    },
  },
);

/** The server cuts what is longer. */
const LONGEST_MESSAGE = 500;

/** Parts that end with a sentence, or at least with a word. */
function inParts(text: string): string[] {
  const parts: string[] = [];
  let rest = text;
  while (rest.length > LONGEST_MESSAGE) {
    const start = rest.slice(0, LONGEST_MESSAGE + 1);
    const sentence = [...start.matchAll(/[.!?…](?=\s)/g)].at(-1);
    const word = start.search(/\s\S*$/);
    const end = sentence ? sentence.index + 1 : word > 0 ? word : LONGEST_MESSAGE;
    parts.push(rest.slice(0, end).trim());
    rest = rest.slice(end).trim();
  }
  return [...parts, rest];
}

@Injectable({ providedIn: 'root' })
export class BilingualRoomService extends SignReading {
  private readonly ngZone = inject(NgZone);
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);
  private readonly createPeerConnection = inject(SIGNBRIDGE_RTC_FACTORY);

  protected connection: HubConnection | null = null;
  private connectionAttempt = 0;
  private videoAttempt = 0;
  private videoAllowed = false;
  private readonly pendingOffers = new Map<string, WebRtcSignal>();
  private readonly pendingCandidates = new Map<string, RTCIceCandidateInit[]>();
  private remotePeerId: string | null = null;
  private readonly peerConnections = new Map<string, RTCPeerConnection>();
  private readonly makingOfferByPeer = new Map<string, boolean>();
  private readonly ignoreOfferByPeer = new Map<string, boolean>();
  private participantsEventSeq = 0;
  private activeApiBaseUrl = '';
  private activeDisplayName = 'Participante';
  private activeLocale: RoomSignLocale = 'LIBRAS-BR';
  private remoteVideoEl: HTMLVideoElement | null = null;
  private localStream: MediaStream | null = null;

  private readonly connectionStatusSignal = signal<RoomConnectionStatus>('disconnected');
  private readonly webrtcStateSignal = signal<WebRtcCallState>('idle');
  private readonly hasRemoteVideoSignal = signal(false);
  private readonly roomIdSignal = signal<string | null>(null);
  private readonly selfConnectionIdSignal = signal<string | null>(null);
  private readonly participantsSignal = signal<readonly RoomParticipant[]>([]);
  private readonly turnConfiguredSignal = signal(false);
  private readonly lgpdPrivacyModeSignal = signal(false);
  private readonly latestAvatarCommandSignal = signal<TargetAvatarCommand | null>(null);
  private readonly latestLiveBlendshapesSignal = signal<LiveBlendshapesRelay | null>(null);
  private readonly liveBlendshapePeakSignal = signal(0);
  private readonly latestTriageAlertSignal = signal<RoomTriageAlert | null>(null);
  private readonly lastPivotLatencyMsSignal = signal(0);
  private readonly degradationReasonSignal = signal<string | null>(null);
  private readonly lastErrorSignal = signal<string | null>(null);
  private readonly chatMessagesSignal = signal<readonly RoomChatMessage[]>([]);
  private readonly readingStateSignal = signal('IDLE');
  private readonly signingStatesSignal = signal<ReadonlyMap<string, SigningState>>(new Map());

  readonly connectionStatus = this.connectionStatusSignal.asReadonly();
  readonly webrtcState = this.webrtcStateSignal.asReadonly();
  readonly hasRemoteVideo = this.hasRemoteVideoSignal.asReadonly();
  readonly roomId = this.roomIdSignal.asReadonly();
  readonly selfConnectionId = this.selfConnectionIdSignal.asReadonly();
  readonly participants = this.participantsSignal.asReadonly();
  readonly turnConfigured = this.turnConfiguredSignal.asReadonly();
  readonly lgpdPrivacyMode = this.lgpdPrivacyModeSignal.asReadonly();
  readonly latestAvatarCommand = this.latestAvatarCommandSignal.asReadonly();
  readonly latestLiveBlendshapes = this.latestLiveBlendshapesSignal.asReadonly();
  readonly liveBlendshapePeak = this.liveBlendshapePeakSignal.asReadonly();
  readonly latestTriageAlert = this.latestTriageAlertSignal.asReadonly();
  readonly lastPivotLatencyMs = this.lastPivotLatencyMsSignal.asReadonly();
  readonly degradationReason = this.degradationReasonSignal.asReadonly();
  readonly lastError = this.lastErrorSignal.asReadonly();
  readonly chatMessages = this.chatMessagesSignal.asReadonly();
  /** What the avatar of the other person did with each message, by the id of the message. */
  readonly signingStates = this.signingStatesSignal.asReadonly();

  /** What the server saw last in the images of this person's camera. */
  readonly readingState = this.readingStateSignal.asReadonly();
  /** What is read goes to the other person, so it is written in the language that person reads. */
  readonly readingLanguage = computed<'pt-BR' | 'en-US'>(() => {
    const self = this.selfConnectionIdSignal();
    return this.participantsSignal().some(
      (person) => person.connectionId !== self && person.locale.startsWith('ASL'),
    )
      ? 'en-US'
      : 'pt-BR';
  });
  readonly signed = new SignedMessage(
    this,
    () => this.readingLanguage(),
    (text) => this.sendRoomMessage(text, 'signed'),
  );

  setLgpdPrivacyMode(enabled: boolean): void {
    this.lgpdPrivacyModeSignal.set(enabled);
    if (enabled) {
      const degraded = this.webrtcStateSignal() === 'degraded-subtitles-only';
      const reason = this.degradationReasonSignal();
      this.stopWebRtcVideo();
      if (degraded) {
        this.webrtcStateSignal.set('degraded-subtitles-only');
        this.degradationReasonSignal.set(reason);
      }
    }
  }

  async fetchIceConfig(apiBaseUrl: string): Promise<IceConfigResponse> {
    const baseUrl = apiBaseUrl.replace(/\/+$/, '');
    const response = await this.fetchFn(`${baseUrl}/api/room/ice-config`, {
      method: 'GET',
    });

    if (!response.ok) {
      throw new Error(`Falha ao obter configuração ICE/STUN/TURN (HTTP ${response.status}).`);
    }

    const config = (await response.json()) as IceConfigResponse;
    this.turnConfiguredSignal.set(config.turnConfigured);
    return config;
  }

  async joinRoom(
    apiBaseUrl: string,
    roomId: string,
    displayName: string,
    locale: RoomSignLocale,
  ): Promise<RoomJoined> {
    const trimmedRoom = roomId.trim();
    if (!trimmedRoom) {
      throw new Error('O identificador da sala não pode estar vazio.');
    }

    this.signed.keepAsText();
    const disconnecting = this.close();
    const attempt = this.connectionAttempt;
    await disconnecting;
    if (attempt !== this.connectionAttempt) throw new Error('Entrada cancelada.');

    this.activeApiBaseUrl = apiBaseUrl.replace(/\/+$/, '');
    this.activeDisplayName = displayName.trim() || 'Participante';
    this.activeLocale = locale;
    this.connectionStatusSignal.set('connecting');
    this.lastErrorSignal.set(null);

    const conn = new HubConnectionBuilder()
      .withUrl(`${this.activeApiBaseUrl}/hubs/room`)
      .withHubProtocol(new MessagePackHubProtocol())
      .withAutomaticReconnect()
      .configureLogging(LogLevel.Warning)
      .build();

    this.connection = conn;
    this.bindHubHandlers(conn, trimmedRoom);

    try {
      await conn.start();
      if (this.connection !== conn) throw new Error('Entrada cancelada.');

      const seqBeforeJoin = this.participantsEventSeq;
      const joined = await conn.invoke<RoomJoined>(
        'JoinRoom',
        trimmedRoom,
        this.activeDisplayName,
        this.activeLocale,
      );

      if (this.connection !== conn) throw new Error('Entrada cancelada.');
      this.roomIdSignal.set(joined.roomId);
      this.selfConnectionIdSignal.set(joined.selfConnectionId);
      if (this.participantsEventSeq === seqBeforeJoin) {
        this.participantsSignal.set(joined.participants);
      }
      this.connectionStatusSignal.set('connected');
      return joined;
    } catch (err: unknown) {
      if (this.connection === conn) {
        this.connection = null;
        this.connectionStatusSignal.set('error');
        this.lastErrorSignal.set(err instanceof Error ? err.message : String(err));
      }
      await conn.stop().catch(() => undefined);
      throw err;
    }
  }

  async updateLocale(locale: RoomSignLocale): Promise<void> {
    this.activeLocale = locale;
    const roomId = this.roomIdSignal();
    if (!roomId || !this.connection || this.connection.state !== HubConnectionState.Connected) {
      return;
    }

    await this.connection.invoke('UpdateLocale', roomId, locale);
  }

  async startWebRtcCall(
    targetConnectionId: string | null,
    localStream: MediaStream | null,
    remoteVideoEl: HTMLVideoElement | null,
  ): Promise<void> {
    const roomId = this.roomIdSignal();
    if (!roomId || !this.connection || this.connection.state !== HubConnectionState.Connected) {
      throw new Error('Conecte-se à sala SignalR antes de iniciar a chamada WebRTC.');
    }

    const connection = this.connection;
    const videoAttempt = ++this.videoAttempt;
    this.remoteVideoEl = remoteVideoEl;
    this.localStream = localStream;
    this.videoAllowed = !this.lgpdPrivacyModeSignal();

    if (this.lgpdPrivacyModeSignal()) {
      this.closeAllPeerConnections();
      this.webrtcStateSignal.set('idle');
      return;
    }

    this.webrtcStateSignal.set('negotiating');
    this.degradationReasonSignal.set(null);

    try {
      const iceConfig = await this.fetchIceConfig(this.activeApiBaseUrl);
      if (videoAttempt !== this.videoAttempt || this.connection !== connection) return;
      const selfId = this.selfConnectionIdSignal();
      const targetIds = targetConnectionId
        ? [targetConnectionId]
        : this.participantsSignal()
            .filter((p) => p.connectionId !== selfId)
            .map((p) => p.connectionId);

      if (!targetIds.length) {
        this.webrtcStateSignal.set('idle');
        return;
      }
      for (const peerTarget of targetIds) {
        const pendingOffer = this.pendingOffers.get(peerTarget);
        if (pendingOffer) {
          this.pendingOffers.delete(peerTarget);
          await this.handleIncomingWebRtcSignal(pendingOffer);
          continue;
        }
        const peerKey = peerTarget ?? '__broadcast__';
        const pc = this.ensurePeerConnection(roomId, peerTarget, iceConfig);
        if (!pc) {
          this.markWebRtcDegraded(
            'RTCPeerConnection indisponível neste navegador; legendas e avatar 3D mantidos.',
          );
          return;
        }

        this.makingOfferByPeer.set(peerKey, true);
        try {
          const offer = await pc.createOffer();
          if (videoAttempt !== this.videoAttempt || this.connection !== connection) return;
          await pc.setLocalDescription(offer);
          if (videoAttempt !== this.videoAttempt || this.connection !== connection) return;
          await connection.invoke('SendOffer', roomId, peerTarget, JSON.stringify(offer));
        } finally {
          this.makingOfferByPeer.set(peerKey, false);
        }
      }
    } catch (err: unknown) {
      if (videoAttempt !== this.videoAttempt || this.connection !== connection) return;
      const reason = err instanceof Error ? err.message : String(err);
      this.markWebRtcDegraded(
        `Negociação WebRTC degradada (${reason}); modo somente legendas e avatar 3D ativo.`,
      );
    }
  }

  stopWebRtcVideo(): void {
    this.videoAttempt++;
    this.videoAllowed = false;
    this.pendingOffers.clear();
    this.pendingCandidates.clear();
    this.closeAllPeerConnections();
    if (this.remoteVideoEl) this.remoteVideoEl.srcObject = null;
    this.remoteVideoEl = null;
    this.remotePeerId = null;
    this.hasRemoteVideoSignal.set(false);
    this.localStream = null;
    this.webrtcStateSignal.set('idle');
    this.degradationReasonSignal.set(null);
  }

  markWebRtcDegraded(
    reason = 'Conexão P2P/TURN indisponível; mantendo legendas em tempo real e avatar 3D.',
  ): void {
    this.stopWebRtcVideo();
    this.webrtcStateSignal.set('degraded-subtitles-only');
    this.degradationReasonSignal.set(reason);
  }

  async sendConceptSign(request: Omit<DirectConceptSignRequest, 'timestampMs'>): Promise<void> {
    if (!this.connection || this.connection.state !== HubConnectionState.Connected) {
      throw new Error('Conexão com a sala não está ativa.');
    }

    const payload: DirectConceptSignRequest = {
      ...request,
      timestampMs: Date.now(),
    };

    await this.connection.invoke('SendConceptSign', payload);
  }

  sendLiveBlendshapes(faceBlendshapes: readonly number[]): void {
    const roomId = this.roomIdSignal();
    if (!roomId || !this.connection || this.connection.state !== HubConnectionState.Connected) {
      return;
    }

    this.liveBlendshapePeakSignal.set(computeBlendshapePeak(faceBlendshapes));
    void this.connection
      .send('SendLiveBlendshapes', roomId, faceBlendshapes)
      .catch(() => undefined);
  }

  sendRoomFrame(frame: HolisticFramePayload): void {
    const roomId = this.roomIdSignal();
    if (!roomId || !this.connection || this.connection.state !== HubConnectionState.Connected) {
      return;
    }

    this.liveBlendshapePeakSignal.set(computeBlendshapePeak(frame.faceBlendshapes));
    void this.connection.send('StreamRoomFrame', roomId, frame).catch(() => undefined);
  }

  async sendRoomMessage(
    text: string,
    kind: 'chat' | 'quick-cue' | 'signed' | 'spoken' = 'chat',
  ): Promise<void> {
    const roomId = this.roomIdSignal();
    const trimmed = text.trim();
    if (
      !roomId ||
      !trimmed ||
      !this.connection ||
      this.connection.state !== HubConnectionState.Connected ||
      this.connectionStatusSignal() !== 'connected'
    ) {
      throw new Error('Conexão com a sala não está ativa.');
    }

    for (const part of inParts(trimmed)) {
      await this.connection.invoke('SendRoomMessage', roomId, part, kind);
    }
  }

  /** Says to whoever wrote a message what the avatar on this device is doing with it. */
  reportSigning(messageId: string, state: SigningState): void {
    const roomId = this.roomIdSignal();
    if (!roomId || this.connection?.state !== HubConnectionState.Connected) return;
    void this.connection.send('ReportSigning', roomId, messageId, state).catch(() => undefined);
  }

  disconnect(): Promise<void> {
    this.signed.clear();
    return this.close();
  }

  private async close(): Promise<void> {
    this.connectionAttempt++;
    this.stopWebRtcVideo();
    const existing = this.connection;
    this.connection = null;
    this.connectionStatusSignal.set('disconnected');
    this.roomIdSignal.set(null);
    this.selfConnectionIdSignal.set(null);
    this.participantsSignal.set([]);
    this.chatMessagesSignal.set([]);
    this.signingStatesSignal.set(new Map());
    this.readingStateSignal.set('IDLE');
    this.latestAvatarCommandSignal.set(null);
    this.latestLiveBlendshapesSignal.set(null);
    this.latestTriageAlertSignal.set(null);
    if (existing) await existing.stop().catch(() => undefined);
  }

  private isPolitePeer(remotePeerId: string): boolean {
    const selfId = this.selfConnectionIdSignal() ?? '';
    return selfId < remotePeerId;
  }

  private bindHubHandlers(conn: HubConnection, roomId: string): void {
    conn.onreconnecting(() => {
      this.ngZone.run(() => {
        if (this.connection !== conn) return;
        this.stopWebRtcVideo();
        this.signed.keepAsText();
        this.readingStateSignal.set('IDLE');
        this.connectionStatusSignal.set('reconnecting');
      });
    });

    conn.onreconnected(() => {
      if (this.connection !== conn) return;
      const seqBeforeRejoin = this.participantsEventSeq;
      void conn
        .invoke<RoomJoined>('JoinRoom', roomId, this.activeDisplayName, this.activeLocale)
        .then((joined) => {
          this.ngZone.run(() => {
            if (this.connection !== conn) return;
            this.selfConnectionIdSignal.set(joined.selfConnectionId);
            if (this.participantsEventSeq === seqBeforeRejoin) {
              this.participantsSignal.set(joined.participants);
            }
            this.connectionStatusSignal.set('connected');
          });
        })
        .catch(() => {
          this.ngZone.run(() => {
            if (this.connection !== conn) return;
            this.connectionStatusSignal.set('error');
            this.lastErrorSignal.set('Não foi possível voltar à sala.');
          });
        });
    });

    conn.onclose((err) => {
      this.ngZone.run(() => {
        if (this.connection !== conn) return;
        this.stopWebRtcVideo();
        this.signed.keepAsText();
        this.readingStateSignal.set('IDLE');
        if (err) {
          this.connectionStatusSignal.set('error');
          this.lastErrorSignal.set(err.message);
        } else {
          this.connectionStatusSignal.set('disconnected');
        }
      });
    });

    conn.on('RoomParticipantsChanged', (participants: readonly RoomParticipant[]) => {
      this.ngZone.run(() => {
        if (this.connection !== conn) return;
        this.participantsEventSeq++;
        this.participantsSignal.set(participants);
        const activeIds = new Set(participants.map((p) => p.connectionId));
        for (const peerId of this.pendingOffers.keys()) {
          if (!activeIds.has(peerId)) this.pendingOffers.delete(peerId);
        }
        for (const peerId of this.pendingCandidates.keys()) {
          if (!activeIds.has(peerId)) this.pendingCandidates.delete(peerId);
        }
        for (const peerId of [...this.peerConnections.keys()]) {
          if (peerId !== '__broadcast__' && !activeIds.has(peerId)) {
            this.closePeerConnection(peerId);
          }
        }
        const self = this.selfConnectionIdSignal();
        const peer = participants.find((participant) => participant.connectionId !== self);
        if (
          self &&
          peer &&
          this.localStream &&
          this.videoAllowed &&
          this.webrtcStateSignal() === 'idle' &&
          this.connectionStatusSignal() === 'connected'
        ) {
          void this.startWebRtcCall(peer.connectionId, this.localStream, this.remoteVideoEl).catch(
            () => undefined,
          );
        }
      });
    });

    conn.on('ReceiveWebRtcSignal', (signalDto: WebRtcSignal) => {
      if (this.connection === conn) void this.handleIncomingWebRtcSignal(signalDto);
    });

    conn.on('ReceiveAvatarCommand', (command: TargetAvatarCommand) => {
      this.ngZone.run(() => {
        if (this.connection !== conn) return;
        this.latestAvatarCommandSignal.set(command);
        if (command.faceBlendshapes.length > 0) {
          this.liveBlendshapePeakSignal.set(computeBlendshapePeak(command.faceBlendshapes));
        }
        if (command.timestampMs > 0) {
          this.lastPivotLatencyMsSignal.set(Math.max(0, Date.now() - command.timestampMs));
        }
      });
    });

    conn.on('CameraStatusUpdate', (status: CameraRecognitionStatusUpdate) => {
      this.ngZone.run(() => {
        if (this.connection !== conn) return;
        this.readingStateSignal.set(status.state);
        if (status.run) this.signed.takeRun(status.run);
      });
    });

    conn.on('TranslationUpdate', (result: UnifiedTranslationResult) => {
      this.ngZone.run(() => {
        const text = result.refinedSentence?.trim();
        if (this.connection === conn && text) {
          this.signed.addSentence(result.sequenceId ?? result.timestampMs, text);
        }
      });
    });

    conn.on('ReceiveLiveBlendshapes', (relay: LiveBlendshapesRelay) => {
      this.ngZone.run(() => {
        if (this.connection !== conn) return;
        this.latestLiveBlendshapesSignal.set(relay);
        this.liveBlendshapePeakSignal.set(computeBlendshapePeak(relay.faceBlendshapes));
      });
    });

    conn.on('ReceiveTriageAlert', (alert: RoomTriageAlert) => {
      this.ngZone.run(() => {
        if (this.connection !== conn) return;
        this.latestTriageAlertSignal.set(alert);
      });
    });

    conn.on('ReceiveRoomMessage', (msg: RoomChatMessage) => {
      this.ngZone.run(() => {
        if (this.connection !== conn) return;
        this.chatMessagesSignal.update((current) => [...current.slice(-29), msg]);
      });
    });

    conn.on('SigningReported', ({ messageId, state }: SigningReport) => {
      this.ngZone.run(() => {
        if (this.connection !== conn) return;
        this.signingStatesSignal.update((states) => new Map(states).set(messageId, state));
      });
    });
  }

  private async handleIncomingWebRtcSignal(signalDto: WebRtcSignal): Promise<void> {
    if (this.lgpdPrivacyModeSignal() || signalDto.roomId !== this.roomIdSignal()) return;
    if (!this.videoAllowed) {
      if (!this.participantsSignal().some((p) => p.connectionId === signalDto.fromConnectionId))
        return;
      if (signalDto.signalType === 'offer')
        this.pendingOffers.set(signalDto.fromConnectionId, signalDto);
      if (signalDto.signalType === 'ice-candidate') {
        try {
          this.queueCandidate(signalDto);
        } catch {
          /* Ignore malformed media candidates. */
        }
      }
      return;
    }
    const videoAttempt = this.videoAttempt;
    const connection = this.connection;

    const peerId = signalDto.fromConnectionId;
    try {
      const roomId = signalDto.roomId;
      if (signalDto.signalType === 'offer') {
        const existingPc = this.peerConnections.get(peerId) ?? null;
        const iceConfig =
          existingPc === null
            ? await this.fetchIceConfig(this.activeApiBaseUrl).catch(() => ({
                iceServers: [],
                turnConfigured: false,
              }))
            : { iceServers: [], turnConfigured: this.turnConfiguredSignal() };

        if (videoAttempt !== this.videoAttempt || this.connection !== connection) return;
        const pc = this.ensurePeerConnection(roomId, peerId, iceConfig);
        if (!pc) {
          this.markWebRtcDegraded(
            'RTCPeerConnection indisponível ao receber oferta; legendas ativas.',
          );
          return;
        }

        const makingOffer = this.makingOfferByPeer.get(peerId) ?? false;
        const signalingState = pc.signalingState ?? 'stable';
        const offerCollision = makingOffer || signalingState !== 'stable';
        const polite = this.isPolitePeer(peerId);

        if (offerCollision && !polite) {
          // Impolite peer drops colliding incoming offer to break glare deterministically.
          this.ignoreOfferByPeer.set(peerId, true);
          return;
        }

        this.ignoreOfferByPeer.set(peerId, false);
        if (offerCollision && polite && signalingState !== 'stable') {
          await pc.setLocalDescription({ type: 'rollback' }).catch(() => undefined);
        }

        const remoteDesc = JSON.parse(signalDto.payloadJson) as RTCSessionDescriptionInit;
        await pc.setRemoteDescription(remoteDesc);
        await this.flushCandidates(peerId, pc);
        const answer = await pc.createAnswer();
        if (videoAttempt !== this.videoAttempt || this.connection !== connection) return;
        await pc.setLocalDescription(answer);
        if (videoAttempt !== this.videoAttempt || this.connection !== connection) return;
        await connection?.invoke('SendAnswer', roomId, peerId, JSON.stringify(answer));
        return;
      }

      const pc = this.peerConnections.get(peerId);
      if (!pc) {
        if (signalDto.signalType === 'ice-candidate') this.queueCandidate(signalDto);
        return;
      }

      if (signalDto.signalType === 'answer') {
        const remoteDesc = JSON.parse(signalDto.payloadJson) as RTCSessionDescriptionInit;
        await pc.setRemoteDescription(remoteDesc);
        await this.flushCandidates(peerId, pc);
        return;
      }

      if (signalDto.signalType === 'ice-candidate') {
        if (this.ignoreOfferByPeer.get(peerId)) {
          return;
        }
        if (!pc.remoteDescription) {
          this.queueCandidate(signalDto);
          return;
        }
        await pc.addIceCandidate(JSON.parse(signalDto.payloadJson) as RTCIceCandidateInit);
      }
    } catch (err: unknown) {
      if (videoAttempt !== this.videoAttempt || this.connection !== connection) return;
      const reason = err instanceof Error ? err.message : String(err);
      this.markWebRtcDegraded(
        `Falha na sinalização WebRTC (${reason}); legendas e avatar 3D mantidos.`,
      );
    }
  }

  private queueCandidate(signalDto: WebRtcSignal): void {
    const peer = signalDto.fromConnectionId;
    const entries = this.pendingCandidates.get(peer) ?? [];
    if (entries.length >= 32) return;
    entries.push(JSON.parse(signalDto.payloadJson) as RTCIceCandidateInit);
    this.pendingCandidates.set(peer, entries);
  }

  private async flushCandidates(peer: string, connection: RTCPeerConnection): Promise<void> {
    const entries = this.pendingCandidates.get(peer) ?? [];
    this.pendingCandidates.delete(peer);
    for (const candidate of entries) {
      if (this.peerConnections.get(peer) !== connection) return;
      await connection.addIceCandidate(candidate).catch(() => undefined);
    }
  }

  private ensurePeerConnection(
    roomId: string,
    targetConnectionId: string | null,
    iceConfig: IceConfigResponse,
  ): RTCPeerConnection | null {
    const peerKey = targetConnectionId ?? '__broadcast__';
    const existing = this.peerConnections.get(peerKey);
    if (existing) {
      return existing;
    }

    const rtcServers: RTCIceServer[] = iceConfig.iceServers.map((s) => ({
      urls: [...s.urls],
      ...(s.username ? { username: s.username } : {}),
      ...(s.credential ? { credential: s.credential } : {}),
    }));

    const pc = this.createPeerConnection({ iceServers: rtcServers });
    if (!pc) {
      return null;
    }

    if (this.localStream) {
      for (const track of this.localStream.getTracks()) {
        pc.addTrack(track, this.localStream);
      }
    }

    pc.onicecandidate = (event) => {
      if (event.candidate && this.connection?.state === HubConnectionState.Connected) {
        void this.connection
          .invoke(
            'SendIceCandidate',
            roomId,
            targetConnectionId,
            JSON.stringify(event.candidate.toJSON()),
          )
          .catch(() => undefined);
      }
    };

    pc.ontrack = (event) => {
      const stream = event.streams[0];
      if (!this.remoteVideoEl || !stream || !this.videoAllowed) return;
      this.remotePeerId = peerKey;
      this.remoteVideoEl.srcObject = stream;
      const update = () =>
        this.ngZone.run(() => {
          if (this.remotePeerId === peerKey && this.remoteVideoEl?.srcObject === stream) {
            this.hasRemoteVideoSignal.set(
              stream.getVideoTracks().some((track) => track.readyState === 'live' && !track.muted),
            );
          }
        });
      update();
      if (event.track?.kind === 'video') {
        for (const type of ['mute', 'unmute', 'ended']) event.track.addEventListener(type, update);
      }
    };

    pc.onconnectionstatechange = () => {
      if (pc.connectionState === 'connected') {
        this.webrtcStateSignal.set('connected');
      } else if (pc.connectionState === 'failed' || pc.connectionState === 'disconnected') {
        this.markWebRtcDegraded(
          'Conexão WebRTC P2P/TURN interrompida; legendas e avatar 3D preservados.',
        );
      }
    };

    this.peerConnections.set(peerKey, pc);
    return pc;
  }

  private closePeerConnection(peerKey: string): void {
    const pc = this.peerConnections.get(peerKey);
    if (pc) {
      pc.onicecandidate = null;
      pc.ontrack = null;
      pc.onconnectionstatechange = null;
      pc.close();
      this.peerConnections.delete(peerKey);
    }
    if (this.remotePeerId === peerKey) {
      if (this.remoteVideoEl) this.remoteVideoEl.srcObject = null;
      this.remotePeerId = null;
      this.hasRemoteVideoSignal.set(false);
      this.webrtcStateSignal.set('idle');
    }
    this.pendingCandidates.delete(peerKey);
    this.makingOfferByPeer.delete(peerKey);
    this.ignoreOfferByPeer.delete(peerKey);
  }

  private closeAllPeerConnections(): void {
    for (const peerKey of [...this.peerConnections.keys()]) {
      this.closePeerConnection(peerKey);
    }
  }
}
