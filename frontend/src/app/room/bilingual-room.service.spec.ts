import { TestBed } from '@angular/core/testing';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import { BilingualRoomService, SIGNBRIDGE_RTC_FACTORY } from './bilingual-room.service';
import { buildLiveFacialBlendshapes, IceConfigResponse } from './room.contracts';

interface MockPeerConnectionStub {
  connectionState: RTCPeerConnectionState;
  signalingState?: RTCSignalingState;
  onicecandidate: ((ev: RTCPeerConnectionIceEvent) => void) | null;
  ontrack: ((ev: RTCTrackEvent) => void) | null;
  onconnectionstatechange: (() => void) | null;
  addTrack: jest.Mock;
  createOffer: jest.Mock<Promise<RTCSessionDescriptionInit>>;
  createAnswer: jest.Mock<Promise<RTCSessionDescriptionInit>>;
  setLocalDescription: jest.Mock<Promise<void>>;
  setRemoteDescription: jest.Mock<Promise<void>>;
  addIceCandidate: jest.Mock<Promise<void>>;
  close: jest.Mock;
}

function createFakeHubConnection(initialSelfId = 'conn-a') {
  const handlers = new Map<string, (...args: unknown[]) => void>();
  let reconnecting: () => void = () => undefined;
  return {
    state: 'Connected',
    handlers,
    on: jest.fn((event: string, cb: (...args: unknown[]) => void) => {
      handlers.set(event, cb);
    }),
    onreconnecting: jest.fn((cb: () => void) => {
      reconnecting = cb;
    }),
    drop: () => reconnecting(),
    onreconnected: jest.fn(),
    onclose: jest.fn(),
    start: jest.fn(async () => undefined),
    stop: jest.fn(async () => undefined),
    send: jest.fn(async () => undefined),
    invoke: jest.fn(async (method: string) => {
      if (method === 'JoinRoom') {
        return {
          roomId: 'room-1',
          selfConnectionId: initialSelfId,
          participants: [
            { connectionId: initialSelfId, displayName: 'Ana', locale: 'LIBRAS-BR' },
            { connectionId: 'conn-b', displayName: 'John', locale: 'ASL-US' },
          ],
        };
      }
      return undefined;
    }),
  };
}

describe('BilingualRoomService', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('fetches ICE server config including STUN/TURN status', async () => {
    const mockConfig: IceConfigResponse = {
      iceServers: [{ urls: ['stun:stun.l.google.com:19302'] }],
      turnConfigured: false,
    };

    const fetchMock = jest.fn(async () => ({
      ok: true,
      status: 200,
      json: async () => mockConfig,
    })) as unknown as typeof fetch;

    TestBed.configureTestingModule({
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    });

    const service = TestBed.inject(BilingualRoomService);
    const config = await service.fetchIceConfig('http://127.0.0.1:5050/');

    expect(config.iceServers[0].urls[0]).toContain('stun:');
    expect(service.turnConfigured()).toBe(false);
    expect(fetchMock).toHaveBeenCalledWith('http://127.0.0.1:5050/api/room/ice-config', {
      method: 'GET',
    });
  });

  it('negotiates WebRTC offer and degrades gracefully when TURN/ICE fails', async () => {
    const mockConfig: IceConfigResponse = {
      iceServers: [{ urls: ['stun:stun.l.google.com:19302'] }],
      turnConfigured: true,
    };

    const fetchMock = jest.fn(async () => ({
      ok: true,
      status: 200,
      json: async () => mockConfig,
    })) as unknown as typeof fetch;

    const fakePc: MockPeerConnectionStub = {
      connectionState: 'new',
      onicecandidate: null,
      ontrack: null,
      onconnectionstatechange: null,
      addTrack: jest.fn(),
      createOffer: jest.fn(async () => ({ type: 'offer' as const, sdp: 'v=0' })),
      createAnswer: jest.fn(async () => ({ type: 'answer' as const, sdp: 'v=0' })),
      setLocalDescription: jest.fn(async () => undefined),
      setRemoteDescription: jest.fn(async () => undefined),
      addIceCandidate: jest.fn(async () => undefined),
      close: jest.fn(),
    };

    TestBed.configureTestingModule({
      providers: [
        { provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock },
        { provide: SIGNBRIDGE_RTC_FACTORY, useValue: () => fakePc as unknown as RTCPeerConnection },
      ],
    });

    const service = TestBed.inject(BilingualRoomService);
    const fakeHub = createFakeHubConnection();
    const internal = service as unknown as {
      connection: unknown;
      activeApiBaseUrl: string;
      roomIdSignal: { set: (v: string) => void };
      connectionStatusSignal: { set: (v: string) => void };
      bindHubHandlers: (conn: unknown, roomId: string) => void;
    };

    internal.connection = fakeHub;
    internal.activeApiBaseUrl = 'http://127.0.0.1:5050';
    internal.roomIdSignal.set('room-1');
    internal.connectionStatusSignal.set('connected');
    internal.bindHubHandlers(fakeHub, 'room-1');

    await service.startWebRtcCall('conn-b', null, null);
    expect(service.webrtcState()).toBe('negotiating');
    expect(fakeHub.invoke).toHaveBeenCalledWith(
      'SendOffer',
      'room-1',
      'conn-b',
      JSON.stringify({ type: 'offer', sdp: 'v=0' }),
    );

    // Simulate TURN/ICE connection failure -> must degrade to subtitles-only while keeping hub connected
    fakePc.connectionState = 'failed';
    fakePc.onconnectionstatechange?.();

    expect(service.webrtcState()).toBe('degraded-subtitles-only');
    expect(service.connectionStatus()).toBe('connected');
    expect(service.degradationReason()).toContain('legendas');
    expect(fakePc.close).toHaveBeenCalled();

    // Receive translated command with live blendshapes after degradation
    const receiveCmd = fakeHub.handlers.get('ReceiveAvatarCommand');
    const questionWeights = buildLiveFacialBlendshapes('question');
    receiveCmd?.({
      commandId: 'cmd-1',
      timestampMs: Date.now() - 40,
      targetLanguage: 'ASL-US',
      conceptId: 'VERB_HELP',
      animationClipUrl: '/api/clips/concepts/verb_help.glb',
      fingerspellingFallback: null,
      directionalVector: '1S_TO_2S',
      crossFadeSeconds: 0.22,
      faceBlendshapes: questionWeights,
      subtitleText: 'HELP',
    });

    expect(service.latestAvatarCommand()?.subtitleText).toBe('HELP');
    expect(service.liveBlendshapePeak()).toBeCloseTo(0.85, 2);
    expect(service.lastPivotLatencyMs()).toBeLessThan(250);
  });

  function enterRoom(locale: string) {
    TestBed.configureTestingModule({});
    const service = TestBed.inject(BilingualRoomService);
    const hub = createFakeHubConnection();
    const internal = service as unknown as {
      connection: unknown;
      roomIdSignal: { set: (v: string) => void };
      selfConnectionIdSignal: { set: (v: string) => void };
      connectionStatusSignal: { set: (v: string) => void };
      bindHubHandlers: (conn: unknown, roomId: string) => void;
    };
    internal.connection = hub;
    internal.roomIdSignal.set('room-1');
    internal.selfConnectionIdSignal.set('conn-a');
    internal.connectionStatusSignal.set('connected');
    internal.bindHubHandlers(hub, 'room-1');
    hub.handlers.get('RoomParticipantsChanged')?.([
      { connectionId: 'conn-a', displayName: 'Ana', locale: 'LIBRAS-BR' },
      { connectionId: 'conn-b', displayName: 'Bia', locale },
    ]);
    return { service, hub };
  }

  it('sends a long text in parts, because the server cuts it', async () => {
    const { service, hub } = enterRoom('LIBRAS-BR');
    const sentence = `${'Custa 12.50 cada um '.repeat(19).trim()}.`;
    const word = 'palavra '.repeat(80).trim();
    await service.sendRoomMessage(`${sentence} ${sentence} Obrigado.`, 'spoken');
    await service.sendRoomMessage(word);
    await service.sendRoomMessage('a'.repeat(501));
    const sent = hub.invoke.mock.calls.map((call) => (call as unknown as string[])[2]);
    expect(sent.slice(0, 2)).toEqual([sentence, `${sentence} Obrigado.`]);
    expect(sent.slice(2, 4).join(' ')).toBe(word);
    expect(sent.slice(4).map((part) => part.length)).toEqual([500, 1]);
    expect(Math.max(...sent.map((part) => part.length))).toBeLessThanOrEqual(500);
  });

  it('knows what the avatar on the other device did with each message, until the person leaves', async () => {
    const { service, hub } = enterRoom('LIBRAS-BR');
    hub.handlers.get('SigningReported')?.({ messageId: 'm1', state: 'signing' });
    hub.handlers.get('SigningReported')?.({ messageId: 'm2', state: 'text-only' });
    hub.handlers.get('SigningReported')?.({ messageId: 'm1', state: 'signed' });
    expect([...service.signingStates()]).toEqual([
      ['m1', 'signed'],
      ['m2', 'text-only'],
    ]);

    service.reportSigning('m3', 'signing');
    expect(hub.send).toHaveBeenCalledWith('ReportSigning', 'room-1', 'm3', 'signing');

    await service.disconnect();
    expect(service.signingStates().size).toBe(0);
    hub.send.mockClear();
    service.reportSigning('m3', 'signed');
    expect(hub.send).not.toHaveBeenCalled();
  });

  describe('what the person signs', () => {
    const banco = { gloss: 'BANCO', text: 'Banco' };
    const signs = {
      state: 'UNRECOGNIZED_SIGN',
      message: '',
      confidence: 0,
      run: {
        id: 1,
        text: '',
        signs: [{ id: 1, chosen: null, automatic: false, options: [banco] }],
      },
    };

    it('comes back to that person, who answers the doubt before it goes to the room', async () => {
      const { service, hub } = enterRoom('LIBRAS-BR');
      hub.handlers.get('TranslationUpdate')?.({ sequenceId: 1, refinedSentence: 'Boa tarde.' });
      hub.handlers.get('CameraStatusUpdate')?.(signs);
      expect(service.readingState()).toBe('UNRECOGNIZED_SIGN');
      expect(service.signed.text()).toBe('Boa tarde.');
      expect(service.signed.unanswered()).toBe(1);

      await service.signed.choose(service.signed.signs()[0], banco);
      expect(hub.invoke).toHaveBeenCalledWith('ChooseSign', 1, 'BANCO', 'pt-BR');
      await service.signed.send();
      expect(hub.invoke).toHaveBeenCalledWith('EndMessage', true);
      expect(hub.invoke).toHaveBeenCalledWith(
        'SendRoomMessage',
        'room-1',
        'Boa tarde. Banco',
        'signed',
      );
      expect(service.signed.text()).toBe('');
    });

    it('is written in the language of the other person', () => {
      expect(enterRoom('LIBRAS-SP').service.readingLanguage()).toBe('pt-BR');
      TestBed.resetTestingModule();
      expect(enterRoom('ASL-US').service.readingLanguage()).toBe('en-US');
    });

    it('waits for the connection to come back, and ends when the person leaves', async () => {
      const { service, hub } = enterRoom('LIBRAS-BR');
      hub.handlers.get('TranslationUpdate')?.({ sequenceId: 1, refinedSentence: 'Boa tarde.' });
      hub.handlers.get('CameraStatusUpdate')?.(signs);
      hub.drop();
      expect(service.signed.text()).toBe('Boa tarde.');
      expect(service.signed.signs()).toEqual([]);
      expect(service.signed.leavesAlone()).toBe(false);
      expect(service.readingState()).toBe('IDLE');

      await service.disconnect();
      expect(service.signed.text()).toBe('');
    });
  });

  it('waits for explicit video start before applying an incoming media offer', async () => {
    const fakePc = {
      createOffer: jest.fn(),
      createAnswer: jest.fn(async () => ({ type: 'answer', sdp: 'answer' })),
      setLocalDescription: jest.fn(async () => undefined),
      setRemoteDescription: jest.fn(async () => undefined),
      addIceCandidate: jest.fn(async () => undefined),
      close: jest.fn(),
    };
    const createPc = jest.fn(() => fakePc as unknown as RTCPeerConnection);
    TestBed.configureTestingModule({
      providers: [
        {
          provide: SIGNBRIDGE_FETCH_FN,
          useValue: async () => ({
            ok: true,
            json: async () => ({ iceServers: [], turnConfigured: false }),
          }),
        },
        { provide: SIGNBRIDGE_RTC_FACTORY, useValue: createPc },
      ],
    });
    const service = TestBed.inject(BilingualRoomService);
    const hub = createFakeHubConnection();
    const internal = service as unknown as {
      connection: unknown;
      roomIdSignal: { set: (v: string) => void };
      bindHubHandlers: (conn: unknown, roomId: string) => void;
    };
    internal.connection = hub;
    internal.roomIdSignal.set('room-opt-in');
    internal.bindHubHandlers(hub, 'room-opt-in');
    hub.handlers.get('RoomParticipantsChanged')?.([
      { connectionId: 'conn-b', displayName: 'Maria', locale: 'LIBRAS-BR' },
    ]);
    hub.handlers.get('ReceiveWebRtcSignal')?.({
      roomId: 'room-opt-in',
      fromConnectionId: 'conn-b',
      signalType: 'offer',
      payloadJson: JSON.stringify({ type: 'offer', sdp: 'offered' }),
    });
    expect(createPc).not.toHaveBeenCalled();
    expect(hub.invoke).not.toHaveBeenCalled();
    await service.startWebRtcCall('conn-b', null, null);
    expect(fakePc.setRemoteDescription).toHaveBeenCalledWith({ type: 'offer', sdp: 'offered' });
    expect(fakePc.createOffer).not.toHaveBeenCalled();
    expect(hub.invoke).toHaveBeenCalledWith(
      'SendAnswer',
      'room-opt-in',
      'conn-b',
      JSON.stringify({ type: 'answer', sdp: 'answer' }),
    );
  });

  it('resolves WebRTC offer collision (glare) via Polite Peer and blocks P2P in LGPD Privacy Mode', async () => {
    const mockConfig: IceConfigResponse = {
      iceServers: [{ urls: ['stun:stun.l.google.com:19302'] }],
      turnConfigured: false,
    };

    const fetchMock = jest.fn(async () => ({
      ok: true,
      status: 200,
      json: async () => mockConfig,
    })) as unknown as typeof fetch;

    const fakePc: MockPeerConnectionStub = {
      connectionState: 'new',
      signalingState: 'have-local-offer',
      onicecandidate: null,
      ontrack: null,
      onconnectionstatechange: null,
      addTrack: jest.fn(),
      createOffer: jest.fn(async () => ({ type: 'offer' as const, sdp: 'v=0' })),
      createAnswer: jest.fn(async () => ({ type: 'answer' as const, sdp: 'v=0' })),
      setLocalDescription: jest.fn(async () => undefined),
      setRemoteDescription: jest.fn(async () => undefined),
      addIceCandidate: jest.fn(async () => undefined),
      close: jest.fn(),
    };

    TestBed.configureTestingModule({
      providers: [
        { provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock },
        { provide: SIGNBRIDGE_RTC_FACTORY, useValue: () => fakePc as unknown as RTCPeerConnection },
      ],
    });

    const service = TestBed.inject(BilingualRoomService);
    const fakeHub = createFakeHubConnection('conn-z'); // 'conn-z' > 'conn-b' => impolite peer
    const internal = service as unknown as {
      connection: unknown;
      activeApiBaseUrl: string;
      roomIdSignal: { set: (v: string) => void };
      selfConnectionIdSignal: { set: (v: string) => void };
      connectionStatusSignal: { set: (v: string) => void };
      bindHubHandlers: (conn: unknown, roomId: string) => void;
      handleIncomingWebRtcSignal: (sig: unknown) => Promise<void>;
    };

    internal.connection = fakeHub;
    internal.activeApiBaseUrl = 'http://127.0.0.1:5050';
    internal.roomIdSignal.set('room-glare');
    internal.selfConnectionIdSignal.set('conn-z');
    internal.connectionStatusSignal.set('connected');
    internal.bindHubHandlers(fakeHub, 'room-glare');

    await service.startWebRtcCall('conn-b', null, null);
    await internal.handleIncomingWebRtcSignal({
      roomId: 'room-glare',
      fromConnectionId: 'conn-b',
      targetConnectionId: 'conn-z',
      signalType: 'offer',
      payloadJson: JSON.stringify({ type: 'offer', sdp: 'v=0' }),
    });

    // Impolite peer drops colliding offer without sending an answer
    expect(fakePc.createAnswer).not.toHaveBeenCalled();

    // Polite peer ('conn-a' < 'conn-b') rolls back and answers colliding offer
    internal.selfConnectionIdSignal.set('conn-a');
    await internal.handleIncomingWebRtcSignal({
      roomId: 'room-glare',
      fromConnectionId: 'conn-b',
      targetConnectionId: 'conn-a',
      signalType: 'offer',
      payloadJson: JSON.stringify({ type: 'offer', sdp: 'v=0' }),
    });

    expect(fakePc.setLocalDescription).toHaveBeenCalledWith({ type: 'rollback' });
    expect(fakePc.createAnswer).toHaveBeenCalled();

    // Enabling LGPD Privacy Mode tears down peer connections immediately
    service.setLgpdPrivacyMode(true);
    expect(service.lgpdPrivacyMode()).toBe(true);
    expect(fakePc.close).toHaveBeenCalled();
  });
});
