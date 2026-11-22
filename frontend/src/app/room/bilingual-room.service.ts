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
  private peerConnection: RTCPeerConnection | null = null;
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
  private readonly latestAvatarCommandSignal = signal<TargetAvatarCommand | null>(null);
  private readonly latestLiveBlendshapesSignal = signal<LiveBlendshapesRelay | null>(null);
  private readonly liveBlendshapePeakSignal = signal(0);
  private readonly latestTriageAlertSignal = signal<RoomTriageAlert | null>(null);
  private readonly lastPivotLatencyMsSignal = signal(0);
  private readonly degradationReasonSignal = signal<string | null>(null);
  private readonly lastErrorSignal = signal<string | null>(null);

  readonly connectionStatus = this.connectionStatusSignal.asReadonly();
  readonly webrtcState = this.webrtcStateSignal.asReadonly();
  readonly roomId = this.roomIdSignal.asReadonly();
  readonly selfConnectionId = this.selfConnectionIdSignal.asReadonly();
  readonly participants = this.participantsSignal.asReadonly();
  readonly turnConfigured = this.turnConfiguredSignal.asReadonly();
  readonly latestAvatarCommand = this.latestAvatarCommandSignal.asReadonly();
  readonly latestLiveBlendshapes = this.latestLiveBlendshapesSignal.asReadonly();
  readonly liveBlendshapePeak = this.liveBlendshapePeakSignal.asReadonly();
  readonly latestTriageAlert = this.latestTriageAlertSignal.asReadonly();
  readonly lastPivotLatencyMs = this.lastPivotLatencyMsSignal.asReadonly();
  readonly degradationReason = this.degradationReasonSignal.asReadonly();
  readonly lastError = this.lastErrorSignal.asReadonly();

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
    this.webrtcStateSignal.set('negotiating');
    this.degradationReasonSignal.set(null);

    try {
      const iceConfig = await this.fetchIceConfig(this.activeApiBaseUrl);
      const pc = this.ensurePeerConnection(roomId, targetConnectionId, iceConfig);
      if (!pc) {
        this.markWebRtcDegraded(
          'RTCPeerConnection indisponível neste navegador; legendas e avatar 3D mantidos.',
        );
        return;
      }

      const offer = await pc.createOffer();
      await pc.setLocalDescription(offer);
      await this.connection.invoke('SendOffer', roomId, targetConnectionId, JSON.stringify(offer));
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
    this.closePeerConnection();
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

  async disconnect(): Promise<void> {
    this.closePeerConnection();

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
  }

  private async handleIncomingWebRtcSignal(signalDto: WebRtcSignal): Promise<void> {
    try {
      const roomId = signalDto.roomId;
      if (signalDto.signalType === 'offer') {
        const iceConfig =
          this.peerConnection === null
            ? await this.fetchIceConfig(this.activeApiBaseUrl).catch(() => ({
                iceServers: [],
                turnConfigured: false,
              }))
            : { iceServers: [], turnConfigured: this.turnConfiguredSignal() };

        const pc = this.ensurePeerConnection(roomId, signalDto.fromConnectionId, iceConfig);
        if (!pc) {
          this.markWebRtcDegraded(
            'RTCPeerConnection indisponível ao receber oferta; legendas ativas.',
          );
          return;
        }

        const remoteDesc = JSON.parse(signalDto.payloadJson) as RTCSessionDescriptionInit;
        await pc.setRemoteDescription(remoteDesc);
        const answer = await pc.createAnswer();
        await pc.setLocalDescription(answer);
        await this.connection?.invoke(
          'SendAnswer',
          roomId,
          signalDto.fromConnectionId,
          JSON.stringify(answer),
        );
        return;
      }

      if (signalDto.signalType === 'answer' && this.peerConnection) {
        const remoteDesc = JSON.parse(signalDto.payloadJson) as RTCSessionDescriptionInit;
        await this.peerConnection.setRemoteDescription(remoteDesc);
        return;
      }

      if (signalDto.signalType === 'ice-candidate' && this.peerConnection) {
        const candidate = JSON.parse(signalDto.payloadJson) as RTCIceCandidateInit;
        await this.peerConnection.addIceCandidate(candidate);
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
    if (this.peerConnection) {
      return this.peerConnection;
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

    this.peerConnection = pc;
    return pc;
  }

  private closePeerConnection(): void {
    if (this.peerConnection) {
      this.peerConnection.onicecandidate = null;
      this.peerConnection.ontrack = null;
      this.peerConnection.onconnectionstatechange = null;
      this.peerConnection.close();
      this.peerConnection = null;
    }
  }
}
