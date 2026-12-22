import { TestBed } from '@angular/core/testing';
import { QueuedClipItem } from './animation-queue.controller';
import { AvatarViewerComponent } from './avatar-viewer.component';

describe('AvatarViewerComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AvatarViewerComponent],
    }).compileComponents();
  });

  it('shows unavailable state without WebGL and exposes fallback gloss instead of playing badge', () => {
    const fixture = TestBed.createComponent(AvatarViewerComponent);
    fixture.detectChanges();

    const viewer = fixture.componentInstance;
    expect(viewer.isReady()).toBe(true);
    expect(viewer.stageState()).toBe('unavailable');

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="avatar-stage-state"]')?.textContent?.trim()).toBe(
      'Avatar 3D indisponível',
    );
    expect(el.querySelector('[data-testid="avatar-unavailable-overlay"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="stage-demo-thumbnail"]')).not.toBeNull();
    expect(el.querySelector('[data-testid="fallback-demo-btn"]')?.textContent?.trim()).toBe(
      'Reproduzir exemplo',
    );
    expect(el.textContent).not.toContain('WebGL');

    fixture.componentRef.setInput('fallbackCoverageState', 'covered');
    fixture.componentRef.setInput(
      'fallbackVideoUrl',
      'assets/videos/sinais/quero-agua-por-favor.webm',
    );
    fixture.componentRef.setInput(
      'fallbackCaptionVttUrl',
      'assets/videos/sinais/quero-agua-por-favor.vtt',
    );

    const queue: QueuedClipItem[] = [
      {
        id: 'clip-0-VERB_WANT',
        label: 'QUERER',
        conceptId: 'VERB_WANT',
        clipUrl: 'http://127.0.0.1:5050/api/clips/concepts/verb_want.glb',
        isFingerspelling: false,
        letter: null,
        directionalVector: 'NONE',
        facialExpressionHint: 'NEUTRAL',
        crossFadeSeconds: 0.22,
      },
      {
        id: 'clip-1-NOUN_WATER',
        label: 'AGUA',
        conceptId: 'NOUN_WATER',
        clipUrl: 'http://127.0.0.1:5050/api/clips/concepts/noun_water.glb',
        isFingerspelling: false,
        letter: null,
        directionalVector: 'NONE',
        facialExpressionHint: 'NEUTRAL',
        crossFadeSeconds: 0.22,
      },
    ];

    viewer.playSequence(queue);
    fixture.detectChanges();

    expect(viewer.totalQueuedClips()).toBe(2);
    expect(viewer.activeClipLabel()).toBe('QUERER');
    expect(el.querySelector('[data-testid="libras-fallback-video"]')).not.toBeNull();

    fixture.componentRef.setInput('fallbackCoverageState', 'uncovered');
    fixture.componentRef.setInput('fallbackVideoUrl', null);
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="libras-uncovered-notice"]')?.textContent).toContain(
      'Ainda não temos esta frase em Libras',
    );
    expect(
      el.querySelectorAll('[data-testid="fallback-available-example-btn"]').length,
    ).toBeGreaterThan(0);

    fixture.componentRef.setInput('fallbackUncoveredKind', 'variant');
    fixture.componentRef.setInput('fallbackTargetLocale', 'LIBRAS-BA');
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="libras-uncovered-notice"]')?.textContent).toContain(
      'Ainda não há clipe em vídeo para LIBRAS-BA',
    );

    viewer.stopSequence();
    fixture.detectChanges();

    expect(viewer.activeClipLabel()).toBeNull();
    expect(viewer.isPlayingQueue()).toBe(false);
  });

  it('increments framesReceived on manual left hand pulse', () => {
    const fixture = TestBed.createComponent(AvatarViewerComponent);
    try {
      fixture.detectChanges();

      const viewer = fixture.componentInstance;
      expect(viewer.framesReceived()).toBe(0);

      viewer.pulseTestLeftHand();
      expect(viewer.framesReceived()).toBe(1);
    } finally {
      fixture.destroy();
    }
  });

  it('updates activeBlendshapePeak and host attribute when applying live blendshapes', () => {
    const fixture = TestBed.createComponent(AvatarViewerComponent);
    try {
      fixture.detectChanges();

      const viewer = fixture.componentInstance;
      const weights = new Array<number>(52).fill(0);
      weights[45] = 0.85;

      viewer.applyLiveBlendshapes(weights);
      fixture.detectChanges();

      expect(viewer.activeBlendshapePeak()).toBe(0.85);
      const hostEl = fixture.nativeElement.querySelector(
        '[data-testid="avatar-ready"]',
      ) as HTMLElement;
      expect(hostEl.getAttribute('data-blendshape-peak')).toBe('0.85');
    } finally {
      fixture.destroy();
    }
  });
});
