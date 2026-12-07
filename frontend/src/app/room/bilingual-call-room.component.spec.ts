import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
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
      });
      fixture.detectChanges();

      expect(
        fixture.nativeElement.querySelector('[data-testid="room-subtitle"]')?.textContent,
      ).toContain('HELP');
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
    } finally {
      fixture.destroy();
    }
  }, 15_000);
});
