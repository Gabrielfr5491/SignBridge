import { ChangeDetectionStrategy, Component, forwardRef, input, signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { QueuedClipItem } from '../avatar/animation-queue.controller';
import { AvatarViewerComponent } from '../avatar/avatar-viewer.component';
import { ShellStatusService } from '../config/shell-status.service';
import {
  BrowserSpeechRecognitionConstructor,
  WindowWithSpeechRecognition,
} from '../translation/speech-recognition.types';
import { SpeechSynthesisService } from '../translation/speech-synthesis.service';
import { TextToSignService } from '../translation/text-to-sign.service';
import { SignReading } from '../transport/sign-reading';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import { BilingualCallRoomComponent } from './bilingual-call-room.component';
import { BilingualRoomService } from './bilingual-room.service';
import {
  buildLiveFacialBlendshapes,
  LiveBlendshapesRelay,
  RoomChatMessage,
  RoomJoined,
  RoomParticipant,
  RoomTriageAlert,
  SigningState,
  TargetAvatarCommand,
} from './room.contracts';
import { SignedMessage } from './signed-message';

function createMockRoomService(otherLocale = 'ASL-US') {
  const connectionStatus = signal<'disconnected' | 'connected'>('disconnected');
  const webrtcState = signal<'idle' | 'negotiating' | 'connected' | 'degraded-subtitles-only'>(
    'idle',
  );
  const roomId = signal<string | null>(null);
  const selfConnectionId = signal<string | null>(null);
  const participants = signal<readonly RoomParticipant[]>([]);
  const latestAvatarCommand = signal<TargetAvatarCommand | null>(null);
  const latestLiveBlendshapes = signal<LiveBlendshapesRelay | null>(null);
  const liveBlendshapePeak = signal(0);
  const latestTriageAlert = signal<RoomTriageAlert | null>(null);
  const lastPivotLatencyMs = signal(0);
  const degradationReason = signal<string | null>(null);
  const chatMessages = signal<readonly RoomChatMessage[]>([]);
  const signingStates = signal<ReadonlyMap<string, SigningState>>(new Map());

  return {
    connectionStatus: connectionStatus.asReadonly(),
    webrtcState: webrtcState.asReadonly(),
    hasRemoteVideo: signal(false).asReadonly(),
    roomId: roomId.asReadonly(),
    selfConnectionId: selfConnectionId.asReadonly(),
    participants: participants.asReadonly(),
    latestAvatarCommand: latestAvatarCommand.asReadonly(),
    latestLiveBlendshapes: latestLiveBlendshapes.asReadonly(),
    liveBlendshapePeak: liveBlendshapePeak.asReadonly(),
    latestTriageAlert: latestTriageAlert.asReadonly(),
    lastPivotLatencyMs: lastPivotLatencyMs.asReadonly(),
    degradationReason: degradationReason.asReadonly(),
    chatMessages: chatMessages.asReadonly(),
    signingStates: signingStates.asReadonly(),
    reportSigning: jest.fn(),
    readingState: signal('IDLE').asReadonly(),
    readingLanguage: signal('pt-BR').asReadonly(),
    signed: new SignedMessage(
      {} as SignReading,
      () => 'pt-BR',
      async () => undefined,
    ),
    stopWebRtcVideo: jest.fn(),
    sendRoomFrame: jest.fn(),
    joinRoom: jest.fn(async (): Promise<RoomJoined> => {
      connectionStatus.set('connected');
      roomId.set('sala-1');
      selfConnectionId.set('conn-a');
      participants.set([
        { connectionId: 'conn-a', displayName: 'Ana', locale: 'LIBRAS-BR' },
        { connectionId: 'conn-b', displayName: 'John', locale: otherLocale },
      ]);
      return {
        roomId: 'sala-1',
        selfConnectionId: 'conn-a',
        participants: participants(),
      };
    }),
    updateLocale: jest.fn(async () => undefined),
    setLgpdPrivacyMode: jest.fn(),
    startWebRtcCall: jest.fn(async () => {
      webrtcState.set('negotiating');
    }),
    markWebRtcDegraded: jest.fn((reason?: string) => {
      webrtcState.set('degraded-subtitles-only');
      degradationReason.set(reason ?? 'degraded');
    }),
    sendConceptSign: jest.fn(async () => undefined),
    sendLiveBlendshapes: jest.fn((weights: readonly number[]) => {
      liveBlendshapePeak.set(Math.max(...weights));
    }),
    sendRoomMessage: jest.fn(async (text: string, kind = 'chat') => {
      chatMessages.update((prev) => [
        ...prev,
        {
          messageId: `msg-${prev.length + 1}`,
          roomId: 'sala-1',
          senderId: 'conn-a',
          senderName: 'Ana',
          text,
          kind,
          originLabel: 'Original',
          timestampMs: Date.now(),
        },
      ]);
    }),
    disconnect: jest.fn(async () => {
      connectionStatus.set('disconnected');
    }),
    reportForTest(messageId: string, state: SigningState) {
      signingStates.update((states) => new Map(states).set(messageId, state));
    },
    receiveForTest(kind: string, ...texts: string[]) {
      chatMessages.update((prev) => [
        ...prev,
        ...texts.map((text, index) => ({
          messageId: `other-${prev.length + index}`,
          roomId: 'sala-1',
          senderId: 'conn-b',
          senderName: 'Bia',
          text,
          kind,
          originLabel: kind === 'signed' ? 'Tradução automática' : 'Original',
          timestampMs: Date.now(),
        })),
      ]);
    },
    emitCommandForTest(cmd: TargetAvatarCommand) {
      latestAvatarCommand.set(cmd);
      lastPivotLatencyMs.set(28);
      liveBlendshapePeak.set(0.85);
    },
  };
}

/** An avatar that says which signs it was given, because the real one needs WebGL. */
@Component({
  selector: 'sb-avatar-viewer',
  template: '',
  changeDetection: ChangeDetectionStrategy.OnPush,
  providers: [
    { provide: AvatarViewerComponent, useExisting: forwardRef(() => FakeAvatarComponent) },
  ],
})
class FakeAvatarComponent {
  readonly compact = input(false);
  readonly focusFraming = input('default');
  readonly isUnavailable = signal(false);
  readonly isPlayingQueue = signal(false);
  readonly canRepeat = signal(false);
  readonly playbackError = signal<string | null>(null);
  readonly signed: string[] = [];
  readonly prepare = jest.fn();
  readonly refreshLayout = jest.fn();
  readonly repeatLastSequence = jest.fn();

  playSequence(queue: readonly QueuedClipItem[]): void {
    this.signed.push(...queue.map(({ label }) => label));
    this.isPlayingQueue.set(queue.length > 0);
    this.canRepeat.set(queue.length > 0);
  }

  stopSequence(): void {
    this.isPlayingQueue.set(false);
  }
}

/** Each answer of the server may bring the next question. */
async function settled(fixture: ComponentFixture<unknown>): Promise<void> {
  for (let i = 0; i < 6; i++) {
    fixture.detectChanges();
    await Promise.resolve();
  }
  fixture.detectChanges();
}

describe('BilingualCallRoomComponent', () => {
  it('keeps an invite local until explicit join, and only shares the code', async () => {
    const service = createMockRoomService();
    const before = window.location.href;
    window.history.replaceState({}, '', '/room?room=teste-42&name=Ana&locale=ASL-US&autojoin=1');
    try {
      await TestBed.configureTestingModule({
        imports: [BilingualCallRoomComponent],
        providers: [{ provide: BilingualRoomService, useValue: service }],
      }).compileComponents();
      const fixture = TestBed.createComponent(BilingualCallRoomComponent);
      try {
        fixture.detectChanges();
        await fixture.whenStable();
        const url = new URL(fixture.componentInstance.inviteUrl());
        expect(url.pathname).toBe('/room');
        expect(url.search).toBe('?room=teste-42');
        expect(service.joinRoom).not.toHaveBeenCalled();
        expect(fixture.componentInstance.displayNameInput()).toBe('Ana');
      } finally {
        fixture.destroy();
      }
    } finally {
      window.history.replaceState({}, '', before);
    }
  });

  it('stops camera permission that arrives after cancel or leaving the page', async () => {
    const service = createMockRoomService();
    await TestBed.configureTestingModule({
      imports: [BilingualCallRoomComponent],
      providers: [{ provide: BilingualRoomService, useValue: service }],
    }).compileComponents();
    const fixture = TestBed.createComponent(BilingualCallRoomComponent);
    const descriptor = Object.getOwnPropertyDescriptor(navigator, 'mediaDevices');
    let grant!: (stream: MediaStream) => void;
    const getUserMedia = jest.fn(
      () =>
        new Promise<MediaStream>((resolve) => {
          grant = resolve;
        }),
    );
    Object.defineProperty(navigator, 'mediaDevices', {
      configurable: true,
      value: { getUserMedia },
    });
    try {
      const room = fixture.componentInstance;
      const preview = room.toggleLobbyCamera();
      expect(room.isLobbyCameraPending()).toBe(true);
      await room.toggleLobbyCamera();
      const stopPreview = jest.fn();
      grant({ getTracks: () => [{ stop: stopPreview }] } as unknown as MediaStream);
      await preview;
      expect(stopPreview).toHaveBeenCalledTimes(1);
      expect(room.isLobbyCameraActive()).toBe(false);
      expect(service.joinRoom).not.toHaveBeenCalled();

      await room.joinRoom(false);
      expect(getUserMedia).toHaveBeenCalledTimes(1);
      const video = room.startWebRtcVideo();
      fixture.destroy();
      const stopVideo = jest.fn();
      grant({ getTracks: () => [{ stop: stopVideo }] } as unknown as MediaStream);
      await video;
      expect(stopVideo).toHaveBeenCalledTimes(1);
      expect(service.startWebRtcCall).not.toHaveBeenCalled();
    } finally {
      if (descriptor) Object.defineProperty(navigator, 'mediaDevices', descriptor);
      else Reflect.deleteProperty(navigator, 'mediaDevices');
    }
  });

  it('keeps the draft after failed transport and does not claim local delivery', async () => {
    const service = createMockRoomService();
    service.sendRoomMessage.mockRejectedValueOnce(new Error('offline'));
    await TestBed.configureTestingModule({
      imports: [BilingualCallRoomComponent],
      providers: [{ provide: BilingualRoomService, useValue: service }],
    }).compileComponents();
    const fixture = TestBed.createComponent(BilingualCallRoomComponent);
    try {
      const room = fixture.componentInstance;
      await room.joinRoom(false);
      room.chatDraft.set('Preciso de ajuda');
      await room.sendChatSubmit(new Event('submit'));
      expect(room.chatDraft()).toBe('Preciso de ajuda');
      expect(room.allChatMessages()).toEqual([]);
      expect(room.statusMessage()).toContain('Não foi possível enviar');
      await room.sendChatSubmit(new Event('submit'));
      expect(room.chatDraft()).toBe('');
      expect(room.allChatMessages()).toHaveLength(1);
    } finally {
      fixture.destroy();
    }
  });

  it('shows and says what the other person signed, but does not say what this person wrote', async () => {
    const service = createMockRoomService();
    await TestBed.configureTestingModule({
      imports: [BilingualCallRoomComponent],
      providers: [{ provide: BilingualRoomService, useValue: service }],
    }).compileComponents();
    const voice = TestBed.inject(SpeechSynthesisService);
    voice.setEnabled(true);
    const say = jest.spyOn(voice, 'speakNext').mockReturnValue(true);
    const fixture = TestBed.createComponent(BilingualCallRoomComponent);
    try {
      const room = fixture.componentInstance;
      await room.joinRoom(false);
      service.receiveForTest('signed', 'Boa tarde.', 'Quero abrir uma conta.');
      fixture.detectChanges();
      expect(room.captionSpeaker()).toBe('Bia');
      expect(room.captionOrigin()).toBe('Tradução automática');
      expect(room.subtitleText()).toBe('Quero abrir uma conta.');
      expect(say.mock.calls).toEqual([
        ['Boa tarde.', 'pt-BR'],
        ['Quero abrir uma conta.', 'pt-BR'],
      ]);

      await room.sendVisualShortcut('Pode repetir?');
      fixture.detectChanges();
      expect(room.captionOrigin()).toBe('Original');
      expect(say).toHaveBeenCalledTimes(2);

      // The camera writes for whoever reads, but a person writes in their own language.
      service.receiveForTest('chat', 'Good afternoon');
      fixture.detectChanges();
      expect(say).toHaveBeenLastCalledWith('Good afternoon', 'en-US');
    } finally {
      fixture.destroy();
    }
  });

  it('signs with the avatar what the other person writes, one message after the other', async () => {
    const service = createMockRoomService('LIBRAS-BR');
    await TestBed.configureTestingModule({
      imports: [BilingualCallRoomComponent],
      providers: [{ provide: BilingualRoomService, useValue: service }],
    })
      .overrideComponent(BilingualCallRoomComponent, {
        remove: { imports: [AvatarViewerComponent] },
        add: { imports: [FakeAvatarComponent] },
      })
      .compileComponents();
    const ask = jest
      .spyOn(TestBed.inject(TextToSignService), 'sequence')
      .mockImplementation(async (_, { text }) => ({
        queue: [{ label: text } as QueuedClipItem],
        spelled: [],
        missing: [],
        question: null,
      }));
    const fixture = TestBed.createComponent(BilingualCallRoomComponent);
    const settle = () => settled(fixture);
    const line = () =>
      fixture.nativeElement.querySelector('[data-testid="room-avatar-signing"]')?.textContent;
    try {
      const room = fixture.componentInstance;
      await room.joinRoom(false);
      await settle();
      const avatar = fixture.debugElement.query(By.directive(FakeAvatarComponent))
        .componentInstance as FakeAvatarComponent;
      service.receiveForTest('chat', 'Bom dia', 'Espere aqui');
      await settle();
      expect(avatar.signed).toEqual(['Bom dia']);
      expect(ask).toHaveBeenCalledWith(
        room.apiBaseUrl(),
        { text: 'Bom dia', sourceLanguage: 'pt-BR', targetSignLocale: 'LIBRAS-BR' },
        expect.anything(),
      );
      // The caption is already on the last message.
      expect(room.subtitleText()).toBe('Espere aqui');
      expect(line()).toContain('Bom dia');

      // What was signed was seen on video, and what this person wrote needs no signs.
      service.receiveForTest('signed', 'Quero pagar.');
      await room.sendVisualShortcut('Pode repetir?');
      avatar.stopSequence();
      await settle();
      avatar.stopSequence();
      await settle();
      expect(avatar.signed).toEqual(['Bom dia', 'Espere aqui']);
      expect(line()).toBeUndefined();
      expect(service.reportSigning.mock.calls).toEqual([
        ['other-0', 'signing'],
        ['other-0', 'signed'],
        ['other-1', 'signing'],
        ['other-1', 'signed'],
      ]);

      // Nothing of this conversation is left for the next one.
      service.receiveForTest('chat', 'Até logo');
      await settle();
      await room.leaveRoom();
      await settle();
      expect(avatar.isPlayingQueue()).toBe(false);
      expect(avatar.canRepeat()).toBe(false);
    } finally {
      fixture.destroy();
    }
  });

  it('tells whoever writes what the avatar on the other device did with it', async () => {
    const service = createMockRoomService('LIBRAS-SP');
    await TestBed.configureTestingModule({
      imports: [BilingualCallRoomComponent],
      providers: [{ provide: BilingualRoomService, useValue: service }],
    }).compileComponents();
    const ask = jest
      .spyOn(TestBed.inject(TextToSignService), 'sequence')
      .mockResolvedValue({ queue: [], spelled: [], missing: ['glúten'], question: null });
    const fixture = TestBed.createComponent(BilingualCallRoomComponent);
    const report = async (messageId: string, state: SigningState) => {
      service.reportForTest(messageId, state);
      await settled(fixture);
      return text('room-signing-note');
    };
    const text = (id: string) =>
      fixture.nativeElement.querySelector(`[data-testid="${id}"]`).textContent.trim();
    try {
      const room = fixture.componentInstance;
      await room.joinRoom(false);
      fixture.detectChanges();
      room.chatDraft.set('Sem glúten');
      await room.sendChatSubmit(new Event('submit'));
      expect(await report('msg-1', 'text-only')).toBe(
        '“Sem glúten” foi só em texto. O avatar não tem sinal para “glúten”.',
      );
      expect(text('room-chat-list')).toContain('Só em texto');
      // With the signs of the other person, because regions sign some words in another way.
      expect(ask.mock.calls[0][1]).toEqual({
        text: 'Sem glúten',
        sourceLanguage: 'pt-BR',
        targetSignLocale: 'LIBRAS-SP',
      });

      await room.sendVisualShortcut('Pode repetir?');
      expect(await report('msg-2', 'signing')).toContain('sinalizando “Pode repetir?”');
      ask.mockResolvedValue({
        queue: [{ label: 'REPETIR' } as QueuedClipItem],
        spelled: [],
        missing: [],
        question: null,
      });
      expect(await report('msg-2', 'text-only')).toContain(
        'O avatar não está em uso no aparelho da outra pessoa.',
      );
      service.receiveForTest('chat', 'Sim');
      fixture.detectChanges();
      expect(text('room-signing-note')).toBe('');
    } finally {
      fixture.destroy();
    }
  });

  it('sends each sentence that is said, and keeps in the field what could not go', async () => {
    let microphone!: { onresult?: (event: object) => void; onend?: () => void };
    const speech = window as WindowWithSpeechRecognition;
    speech.webkitSpeechRecognition = class {
      constructor() {
        microphone = this as typeof microphone;
      }
      start = () => undefined;
      stop = () => microphone.onend?.();
      abort = () => undefined;
    } as unknown as BrowserSpeechRecognitionConstructor;
    const service = createMockRoomService();
    await TestBed.configureTestingModule({
      imports: [BilingualCallRoomComponent],
      providers: [{ provide: BilingualRoomService, useValue: service }],
    }).compileComponents();
    const fixture = TestBed.createComponent(BilingualCallRoomComponent);
    const button = () => {
      fixture.detectChanges();
      return fixture.nativeElement.querySelector('[data-testid="room-mic"]') as HTMLButtonElement;
    };
    const say = async (transcript: string) => {
      microphone.onresult?.({
        results: { length: 1, item: () => ({ item: () => ({ transcript }) }) },
      });
      fixture.detectChanges();
      const hearing = fixture.nativeElement.querySelector('[data-testid="room-hearing"]');
      expect(hearing.textContent).toContain(transcript);
      microphone.onend?.();
      await fixture.whenStable();
      fixture.detectChanges();
    };
    try {
      const room = fixture.componentInstance;
      await room.joinRoom(false);
      expect(button().textContent).toContain('Falar');
      button().click();
      expect(button().textContent).toContain('Parar');
      await say('bom dia');
      await say('em que posso ajudar');
      expect(service.sendRoomMessage.mock.calls).toEqual([
        ['Bom dia', 'spoken'],
        ['Em que posso ajudar', 'spoken'],
      ]);

      service.sendRoomMessage.mockRejectedValueOnce(new Error('offline'));
      room.chatDraft.set('Espere.');
      await say('já volto');
      expect(room.chatDraft()).toBe('Espere. Já volto');

      // The privacy mode promises that no voice leaves this device.
      room.toggleLgpdPrivacyMode();
      expect(button()).toBeNull();
      expect(room.voice.isOn()).toBe(false);
    } finally {
      fixture.destroy();
      delete speech.webkitSpeechRecognition;
    }
  });

  it('reads Libras each time the camera starts, and only while it is on', async () => {
    const service = createMockRoomService();
    const start = jest.fn<Promise<void>, [{ sessionId: string }]>(async () => undefined);
    await TestBed.configureTestingModule({
      imports: [BilingualCallRoomComponent],
      providers: [
        { provide: BilingualRoomService, useValue: service },
        {
          provide: HolisticCaptureService,
          useValue: {
            createSession: () => ({
              isStreaming: signal(false),
              workerFps: signal(0),
              start,
              stop: jest.fn(),
            }),
          },
        },
      ],
    }).compileComponents();
    const fixture = TestBed.createComponent(BilingualCallRoomComponent);
    const descriptor = Object.getOwnPropertyDescriptor(navigator, 'mediaDevices');
    Object.defineProperty(navigator, 'mediaDevices', {
      configurable: true,
      value: { getUserMedia: async () => ({ getTracks: () => [], getVideoTracks: () => [] }) },
    });
    const play = jest.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
    const panel = () => {
      fixture.detectChanges();
      return fixture.nativeElement.querySelector('[data-testid="room-signing"]');
    };
    try {
      const room = fixture.componentInstance;
      await room.joinRoom(false);
      expect(panel()).toBeNull();
      await room.startWebRtcVideo();
      expect(panel()).not.toBeNull();
      await room.startWebRtcVideo();
      expect(panel()).toBeNull();
      await room.startWebRtcVideo();
      const [first, second] = start.mock.calls.map(([options]) => options.sessionId);
      expect(first).toContain('conn-a');
      expect(second).not.toBe(first);

      room.selectedLocale.set('ASL-US');
      expect(panel()).toBeNull();
    } finally {
      play.mockRestore();
      fixture.destroy();
      if (descriptor) Object.defineProperty(navigator, 'mediaDevices', descriptor);
      else Reflect.deleteProperty(navigator, 'mediaDevices');
    }
  });

  it('joins room, plays translated PiP command with live blendshapes, and survives TURN failure', async () => {
    const mockRoomService = createMockRoomService();

    await TestBed.configureTestingModule({
      imports: [BilingualCallRoomComponent],
      providers: [{ provide: BilingualRoomService, useValue: mockRoomService }],
    }).compileComponents();

    const fixture = TestBed.createComponent(BilingualCallRoomComponent);
    try {
      fixture.detectChanges();

      const joinBtn = fixture.nativeElement.querySelector(
        '[data-testid="room-join-btn"]',
      ) as HTMLButtonElement;
      expect(fixture.nativeElement.querySelector('[data-testid="room-name-input"]')).not.toBeNull();
      joinBtn.click();
      await fixture.whenStable();
      fixture.detectChanges();

      const expandBtn = fixture.nativeElement.querySelector(
        '[data-testid="room-expand-avatar-btn"]',
      ) as HTMLButtonElement;
      expect(expandBtn.getAttribute('aria-pressed')).toBe('false');
      expandBtn.click();
      fixture.detectChanges();
      expect(expandBtn.getAttribute('aria-pressed')).toBe('true');

      const testDrawer = fixture.nativeElement.querySelector(
        '[data-testid="room-test-drawer"]',
      ) as HTMLDetailsElement;
      expect(testDrawer.open).toBe(false);

      expect(mockRoomService.joinRoom).toHaveBeenCalled();
      expect(
        fixture.nativeElement
          .querySelector('[data-testid="room-participants-count"]')
          ?.textContent?.trim(),
      ).toBe('2');

      mockRoomService.emitCommandForTest({
        commandId: 'cmd-help-1',
        timestampMs: Date.now() - 25,
        targetLanguage: 'ASL-US',
        conceptId: 'VERB_HELP',
        animationClipUrl: '/api/clips/concepts/verb_help.glb',
        fingerspellingFallback: null,
        directionalVector: '1S_TO_2S',
        crossFadeSeconds: 0.22,
        faceBlendshapes: buildLiveFacialBlendshapes('question'),
        subtitleText: 'HELP',
        senderName: 'John',
        originLabel: 'Tradução automática',
      });
      fixture.detectChanges();

      expect(
        fixture.nativeElement.querySelector('[data-testid="room-subtitle"]')?.textContent,
      ).toContain('HELP');
      expect(
        fixture.nativeElement.querySelector('[data-testid="room-caption-speaker"]')?.textContent,
      ).toContain('John');
      expect(
        fixture.nativeElement.querySelector('[data-testid="room-caption-origin"]')?.textContent,
      ).toContain('Tradução automática');

      (
        fixture.nativeElement.querySelector(
          '[data-testid="room-shortcut-repeat"]',
        ) as HTMLButtonElement
      ).click();
      await fixture.whenStable();
      fixture.detectChanges();
      expect(mockRoomService.sendRoomMessage).toHaveBeenCalledWith('Pode repetir?', 'quick-cue');
      expect(
        fixture.nativeElement.querySelector('[data-testid="room-chat-list"]')?.textContent,
      ).toContain('Pode repetir?');

      const avatarHost = fixture.nativeElement.querySelector(
        '[data-testid="avatar-ready"]',
      ) as HTMLElement;
      expect(Number(avatarHost.getAttribute('data-blendshape-peak'))).toBeCloseTo(0.85, 2);

      const failBtn = fixture.nativeElement.querySelector(
        '[data-testid="room-simulate-turn-fail-btn"]',
      ) as HTMLButtonElement;
      failBtn.click();
      fixture.detectChanges();

      expect(
        fixture.nativeElement
          .querySelector('[data-testid="room-webrtc-state"]')
          ?.textContent?.trim(),
      ).toBe('degraded-subtitles-only');
      expect(
        fixture.nativeElement.querySelector('[data-testid="room-degradation-banner"]')?.textContent,
      ).toContain('TURN');

      (
        fixture.nativeElement.querySelector(
          '[data-testid="room-simulate-translator-down-btn"]',
        ) as HTMLButtonElement
      ).click();
      fixture.detectChanges();
      expect(
        fixture.nativeElement.querySelector('[data-testid="room-translator-down-banner"]')
          ?.textContent,
      ).toContain('chat de texto');
    } finally {
      fixture.destroy();
    }
  }, 15_000);

  it('keeps camera test enabled and warns next to Entrar na sala when join service is offline', async () => {
    const mockRoomService = createMockRoomService();

    await TestBed.configureTestingModule({
      imports: [BilingualCallRoomComponent],
      providers: [{ provide: BilingualRoomService, useValue: mockRoomService }],
    }).compileComponents();

    const shellStatus = TestBed.inject(ShellStatusService);
    shellStatus.apiHealth.set('offline');

    const fixture = TestBed.createComponent(BilingualCallRoomComponent);
    try {
      fixture.detectChanges();

      const el = fixture.nativeElement as HTMLElement;
      const joinBtn = el.querySelector('[data-testid="room-join-btn"]') as HTMLButtonElement;
      const cameraBtn = el.querySelector(
        '[data-testid="room-lobby-camera-btn"]',
      ) as HTMLButtonElement;
      const offlineWarning = el.querySelector('[data-testid="room-join-offline-warning"]');

      expect(joinBtn.disabled).toBe(true);
      expect(cameraBtn.disabled).toBe(false);
      expect(offlineWarning?.textContent).toContain('A chamada não pode começar agora');
      expect(offlineWarning?.textContent).toContain('Testar câmera');
    } finally {
      fixture.destroy();
    }
  });
});
