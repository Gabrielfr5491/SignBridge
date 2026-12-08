import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ShellStatusService } from '../config/shell-status.service';
import { BilingualCallRoomComponent } from './bilingual-call-room.component';
import { BilingualRoomService } from './bilingual-room.service';
import {
  buildLiveFacialBlendshapes,
  LiveBlendshapesRelay,
  RoomJoined,
  RoomParticipant,
  RoomTriageAlert,
  TargetAvatarCommand,
} from './room.contracts';

function createMockRoomService() {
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
  const chatMessages = signal<readonly import('./room.contracts').RoomChatMessage[]>([]);

  return {
    connectionStatus: connectionStatus.asReadonly(),
    webrtcState: webrtcState.asReadonly(),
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
    joinRoom: jest.fn(async (): Promise<RoomJoined> => {
      connectionStatus.set('connected');
      roomId.set('sala-1');
      selfConnectionId.set('conn-a');
      participants.set([
        { connectionId: 'conn-a', displayName: 'Ana', locale: 'LIBRAS-BR' },
        { connectionId: 'conn-b', displayName: 'John', locale: 'ASL-US' },
      ]);
      return {
        roomId: 'sala-1',
        selfConnectionId: 'conn-a',
        participants: participants(),
      };
    }),
    updateLocale: jest.fn(async () => undefined),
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
    sendRoomMessage: jest.fn(async (text: string, kind: 'chat' | 'quick-cue' = 'chat') => {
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
    emitCommandForTest(cmd: TargetAvatarCommand) {
      latestAvatarCommand.set(cmd);
      lastPivotLatencyMs.set(28);
      liveBlendshapePeak.set(0.85);
    },
  };
}

describe('BilingualCallRoomComponent', () => {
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
