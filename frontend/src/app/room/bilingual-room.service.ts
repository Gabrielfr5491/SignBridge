import { inject, Injectable, InjectionToken, NgZone, signal } from '@angular/core';
import {
  HubConnection,
  HubConnectionBuilder,
  HubConnectionState,
  LogLevel,
} from '@microsoft/signalr';
import { MessagePackHubProtocol } from '@microsoft/signalr-protocol-msgpack';
import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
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
  TargetAvatarCommand,
  WebRtcCallState,
  WebRtcSignal,
} from './room.contracts';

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

@Injectable({ providedIn: 'root' })
export class BilingualRoomService {
  private readonly ngZone = inject(NgZone);
  private readonly fetchFn = inject(SIGNBRIDGE_FETCH_FN);
  private readonly createPeerConnection = inject(SIGNBRIDGE_RTC_FACTORY);

  private connection: HubConnection | null = null;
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

  readonly connectionStatus = this.connectionStatusSignal.asReadonly();
  readonly webrtcState = this.webrtcStateSignal.asReadonly();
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

  setLgpdPrivacyMode(enabled: boolean): void {
    this.lgpdPrivacyModeSignal.set(enabled);
    if (enabled) {
      this.closeAllPeerConnections();
      if (this.webrtcStateSignal() !== 'degraded-subtitles-only') {
        this.webrtcStateSignal.set('idle');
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

    await this.disconnect();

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

    this.bindHubHandlers(conn, trimmedRoom);

    try {
      await conn.start();
      this.connection = conn;
      this.connectionStatusSignal.set('connected');

      const seqBeforeJoin = this.participantsEventSeq;
      const joined = await conn.invoke<RoomJoined>(
        'JoinRoom',
        trimmedRoom,
        this.activeDisplayName,
        this.activeLocale,
      );

      this.roomIdSignal.set(joined.roomId);
      this.selfConnectionIdSignal.set(joined.selfConnectionId);
      if (this.participantsEventSeq === seqBeforeJoin) {
        this.participantsSignal.set(joined.participants);
      }
      return joined;
    } catch (err: unknown) {
      this.connectionStatusSignal.set('error');
      this.lastErrorSignal.set(err instanceof Error ? err.message : String(err));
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

    this.remoteVideoEl = remoteVideoEl;
    this.localStream = localStream;

    if (this.lgpdPrivacyModeSignal()) {
      this.closeAllPeerConnections();
      this.webrtcStateSignal.set('idle');
      return;
    }

    this.webrtcStateSignal.set('negotiating');
    this.degradationReasonSignal.set(null);

    try {
      const iceConfig = await this.fetchIceConfig(this.activeApiBaseUrl);
      const selfId = this.selfConnectionIdSignal();
      const targetIds = targetConnectionId
        ? [targetConnectionId]
        : this.participantsSignal()
            .filter((p) => p.connectionId !== selfId)
            .map((p) => p.connectionId);

      const effectiveTargets = targetIds.length > 0 ? targetIds : [null];
      for (const peerTarget of effectiveTargets) {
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
          await pc.setLocalDescription(offer);
          await this.connection.invoke('SendOffer', roomId, peerTarget, JSON.stringify(offer));
        } finally {
          this.makingOfferByPeer.set(peerKey, false);
        }
      }
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      this.markWebRtcDegraded(
        `Negociação WebRTC degradada (${reason}); modo somente legendas e avatar 3D ativo.`,
      );
    }
  }

  markWebRtcDegraded(
    reason = 'Conexão P2P/TURN indisponível; mantendo legendas em tempo real e avatar 3D.',
  ): void {
    this.closeAllPeerConnections();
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

  async sendRoomMessage(text: string, kind: 'chat' | 'quick-cue' = 'chat'): Promise<void> {
    const roomId = this.roomIdSignal();
    const trimmed = text.trim();
    if (
      !roomId ||
      !trimmed ||
      !this.connection ||
      this.connection.state !== HubConnectionState.Connected
    ) {
      return;
    }

    await this.connection.invoke('SendRoomMessage', roomId, trimmed, kind);
  }

  async disconnect(): Promise<void> {
    this.closeAllPeerConnections();

    if (this.connection) {
      const existing = this.connection;
      this.connection = null;
      await existing.stop().catch(() => undefined);
    }

    this.connectionStatusSignal.set('disconnected');
    this.webrtcStateSignal.set('idle');
    this.roomIdSignal.set(null);
    this.selfConnectionIdSignal.set(null);
    this.participantsSignal.set([]);
    this.degradationReasonSignal.set(null);
    this.chatMessagesSignal.set([]);
  }

  private isPolitePeer(remotePeerId: string): boolean {
    const selfId = this.selfConnectionIdSignal() ?? '';
    return selfId < remotePeerId;
  }

  private bindHubHandlers(conn: HubConnection, roomId: string): void {
    conn.onreconnecting(() => {
      this.ngZone.run(() => {
        this.connectionStatusSignal.set('reconnecting');
      });
    });

    conn.onreconnected(() => {
      this.ngZone.run(() => {
        this.connectionStatusSignal.set('connected');
      });
      const seqBeforeRejoin = this.participantsEventSeq;
      void conn
        .invoke<RoomJoined>('JoinRoom', roomId, this.activeDisplayName, this.activeLocale)
        .then((joined) => {
          this.ngZone.run(() => {
            this.selfConnectionIdSignal.set(joined.selfConnectionId);
            if (this.participantsEventSeq === seqBeforeRejoin) {
              this.participantsSignal.set(joined.participants);
            }
          });
        })
        .catch(() => undefined);
    });

    conn.onclose((err) => {
      this.ngZone.run(() => {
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
        this.participantsEventSeq++;
        this.participantsSignal.set(participants);
        const activeIds = new Set(participants.map((p) => p.connectionId));
        for (const peerId of [...this.peerConnections.keys()]) {
          if (peerId !== '__broadcast__' && !activeIds.has(peerId)) {
            this.closePeerConnection(peerId);
          }
        }
      });
    });

    conn.on('ReceiveWebRtcSignal', (signalDto: WebRtcSignal) => {
      void this.handleIncomingWebRtcSignal(signalDto);
    });

    conn.on('ReceiveAvatarCommand', (command: TargetAvatarCommand) => {
      this.ngZone.run(() => {
        this.latestAvatarCommandSignal.set(command);
        if (command.faceBlendshapes.length > 0) {
          this.liveBlendshapePeakSignal.set(computeBlendshapePeak(command.faceBlendshapes));
        }
        if (command.timestampMs > 0) {
          this.lastPivotLatencyMsSignal.set(Math.max(0, Date.now() - command.timestampMs));
        }
      });
    });

    conn.on('ReceiveLiveBlendshapes', (relay: LiveBlendshapesRelay) => {
      this.ngZone.run(() => {
        this.latestLiveBlendshapesSignal.set(relay);
        this.liveBlendshapePeakSignal.set(computeBlendshapePeak(relay.faceBlendshapes));
      });
    });

    conn.on('ReceiveTriageAlert', (alert: RoomTriageAlert) => {
      this.ngZone.run(() => {
        this.latestTriageAlertSignal.set(alert);
      });
    });

    conn.on('ReceiveRoomMessage', (msg: RoomChatMessage) => {
      this.ngZone.run(() => {
        this.chatMessagesSignal.update((current) => [...current.slice(-29), msg]);
      });
    });
  }

  private async handleIncomingWebRtcSignal(signalDto: WebRtcSignal): Promise<void> {
    if (this.lgpdPrivacyModeSignal()) {
      return;
    }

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
        const answer = await pc.createAnswer();
        await pc.setLocalDescription(answer);
        await this.connection?.invoke('SendAnswer', roomId, peerId, JSON.stringify(answer));
        return;
      }

      const pc = this.peerConnections.get(peerId);
      if (!pc) {
        return;
      }

      if (signalDto.signalType === 'answer') {
        const remoteDesc = JSON.parse(signalDto.payloadJson) as RTCSessionDescriptionInit;
        await pc.setRemoteDescription(remoteDesc);
        return;
      }

      if (signalDto.signalType === 'ice-candidate') {
        if (this.ignoreOfferByPeer.get(peerId)) {
          return;
        }
        const candidate = JSON.parse(signalDto.payloadJson) as RTCIceCandidateInit;
        await pc.addIceCandidate(candidate);
      }
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      this.markWebRtcDegraded(
        `Falha na sinalização WebRTC (${reason}); legendas e avatar 3D mantidos.`,
      );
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
      if (this.remoteVideoEl && event.streams[0]) {
        this.remoteVideoEl.srcObject = event.streams[0];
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
    this.makingOfferByPeer.delete(peerKey);
    this.ignoreOfferByPeer.delete(peerKey);
  }

  private closeAllPeerConnections(): void {
    for (const peerKey of [...this.peerConnections.keys()]) {
      this.closePeerConnection(peerKey);
    }
  }
}
