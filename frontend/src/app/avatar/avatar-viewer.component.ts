import {
  AfterViewInit,
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  inject,
  input,
  NgZone,
  OnDestroy,
  output,
  signal,
  viewChild,
} from '@angular/core';
import * as THREE from 'three';
import { OrbitControls } from 'three/addons/controls/OrbitControls.js';
import { GLTFLoader } from 'three/addons/loaders/GLTFLoader.js';
import { ARKIT_52_BLENDSHAPES } from '../contracts/arkit-blendshapes';
import { HolisticEchoDto } from '../contracts/holistic.contracts';
import { computeAverageFps } from '../telemetry/telemetry.utils';
import {
  AnimationQueueController,
  mapFacialExpressionHintToBlendshapes,
  QueuedClipItem,
} from './animation-queue.controller';
import {
  getNeutralLeftArmPose,
  LeftArmPoseTarget,
  mapLeftHandEchoToPoseTarget,
  solveLimbQuaternions,
} from './left-hand-kinematics';

import { AvatarHandClearance } from './avatar-hand-clearance';

export type AvatarStageState = 'loading' | 'idle' | 'playing' | 'unavailable';
export type AvatarFramingMode = 'default' | 'hands-face';

@Component({
  selector: 'sb-avatar-viewer',
  standalone: true,
  template: `
    <div
      class="sb-avatar-host"
      [class.sb-avatar-compact]="compact()"
      [class.sb-avatar-playing]="stageState() === 'playing'"
      [class.sb-avatar-unavailable]="stageState() === 'unavailable'"
      data-testid="avatar-ready"
      [attr.data-ready]="isReady() ? 'true' : 'false'"
      [attr.data-stage-state]="stageState()"
      [attr.data-blendshape-peak]="activeBlendshapePeak()"
    >
      <div
        #canvasHost
        class="sb-canvas-host"
        role="img"
        aria-label="Renderização 3D do avatar de sinais"
      ></div>

      <div class="sb-stage-top-bar">
        <span
          class="sb-stage-pill"
          [class.sb-stage-pill-playing]="stageState() === 'playing'"
          [class.sb-stage-pill-loading]="stageState() === 'loading'"
          [class.sb-stage-pill-unavailable]="stageState() === 'unavailable'"
          data-testid="avatar-stage-state"
        >
          {{ stageStateBadgeText() }}
        </span>

        @if (!showVideoFallback() && stageState() === 'playing' && totalQueuedClips() > 0) {
          <span class="sb-queue-pill" data-testid="avatar-queue-progress">
            {{ displayQueueStep() }}/{{ totalQueuedClips() }}
          </span>
        }
      </div>

      @if (!compact() && (isReady() || showVideoFallback())) {
        <div class="sb-stage-actions">
          <button
            type="button"
            class="sb-stage-tool-btn"
            data-testid="stage-repeat-btn"
            [disabled]="!canRepeat()"
            (click)="repeatLastSequence()"
          >
            Repetir
          </button>
          <button
            type="button"
            class="sb-stage-tool-btn"
            data-testid="stage-slow-btn"
            [attr.aria-pressed]="playbackSpeed() < 1"
            (click)="toggleSlowMotion()"
          >
            {{ playbackSpeed() < 1 ? 'Mais devagar (0.55x)' : 'Mais devagar' }}
          </button>
          @if (showVideoFallback() ? videoPlaying() : stageState() === 'playing') {
            <button
              type="button"
              class="sb-stage-tool-btn"
              data-testid="via2-stop-btn"
              (click)="stopRequested.emit()"
            >
              Parar
            </button>
          }
          @if (!showVideoFallback() && (stageState() === 'idle' || stageState() === 'playing')) {
            <button
              type="button"
              class="sb-stage-tool-btn"
              [attr.aria-expanded]="adjusting()"
              (click)="adjusting.set(!adjusting())"
            >
              Ajustar
            </button>
            @if (adjusting()) {
              <div class="adjustments" role="group" aria-label="Ajustar enquadramento">
                <button
                  type="button"
                  class="sb-stage-tool-btn"
                  data-testid="stage-zoom-in-btn"
                  aria-label="Aproximar avatar"
                  (click)="zoomBy(-0.22)"
                >
                  Zoom +
                </button>
                <button
                  type="button"
                  class="sb-stage-tool-btn"
                  data-testid="stage-zoom-out-btn"
                  aria-label="Afastar avatar"
                  (click)="zoomBy(0.22)"
                >
                  Zoom −
                </button>
                <button
                  type="button"
                  class="sb-stage-tool-btn"
                  data-testid="avatar-focus-toggle"
                  [attr.aria-pressed]="activeFraming() === 'hands-face'"
                  (click)="toggleFocusFraming()"
                >
                  {{ activeFraming() === 'hands-face' ? 'Visão ampla' : 'Mãos e rosto' }}
                </button>
                <button
                  type="button"
                  class="sb-stage-tool-btn"
                  aria-label="Centralizar câmera 3D"
                  (click)="resetCamera()"
                >
                  Centralizar
                </button>
              </div>
            }
          }
        </div>
      }

      @if (playbackError(); as errMsg) {
        <div class="sb-playback-error" role="alert">
          <span>{{ errMsg }}</span>
          <button type="button" class="sb-error-dismiss" (click)="clearPlaybackError()">
            Fechar
          </button>
        </div>
      }

      @if (stageState() === 'loading' && !showVideoFallback()) {
        <div class="sb-stage-overlay sb-loading-overlay" data-testid="avatar-loading-overlay">
          <div class="sb-skeleton-silhouette" aria-hidden="true"></div>
          <p class="sb-overlay-title">Carregando avatar...</p>
          <p class="sb-overlay-sub">Preparando o avatar de sinais no navegador</p>
        </div>
      }

      @if (showVideoFallback()) {
        <div
          class="sb-stage-overlay sb-unavailable-overlay"
          role="region"
          aria-label="Demonstração em vídeo de Libras"
          data-testid="avatar-unavailable-overlay"
        >
          @if (fallbackCoverageState() === 'covered' && fallbackVideoUrl(); as videoUrl) {
            <div class="sb-video-fallback-wrap">
              <video
                #fallbackVideo
                (playing)="videoPlaying.set(true)"
                (pause)="videoPlaying.set(false)"
                (ended)="videoPlaying.set(false)"
                controls
                playsinline
                preload="metadata"
                class="sb-libras-video"
                data-testid="libras-fallback-video"
                [poster]="fallbackPosterUrl() ?? undefined"
                [src]="videoUrl"
                [playbackRate]="playbackSpeed()"
                aria-label="Demonstração em Libras"
              >
                @if (fallbackCaptionVttUrl(); as vttUrl) {
                  <track kind="captions" srclang="pt-BR" label="Português" [src]="vttUrl" default />
                }
              </video>
            </div>
          } @else if (fallbackCoverageState() === 'uncovered') {
            @if (fallbackUncoveredKind() === 'variant') {
              <p class="sb-overlay-title" data-testid="libras-uncovered-notice">
                Ainda não há clipe em vídeo para {{ fallbackTargetLocale() }}
              </p>
              <p class="sb-overlay-sub">
                Os clipes gravados estão disponíveis em LIBRAS (BR). Escolha um exemplo disponível
                para assistir agora:
              </p>
            } @else {
              <p class="sb-overlay-title" data-testid="libras-uncovered-notice">
                Ainda não temos esta frase em Libras
              </p>
              <p class="sb-overlay-sub">
                Não há clipe gravado para esta frase. Escolha um exemplo disponível abaixo:
              </p>
            }
            <div class="sb-fallback-examples-row">
              @for (example of availableExamplePhrases(); track example) {
                <button
                  type="button"
                  class="sb-btn"
                  [class.sb-btn-primary]="$first"
                  data-testid="fallback-available-example-btn"
                  (click)="onSelectAvailableExample(example)"
                >
                  Reproduzir: “{{ example }}”
                </button>
              }
            </div>
          } @else {
            <div class="sb-demo-thumb-card" data-testid="stage-demo-thumbnail">
              <img
                class="sb-demo-thumb-img"
                [src]="fallbackPosterUrl() ?? 'assets/videos/libras/poster-banheiro.svg'"
                [alt]="'Miniatura da demonstração em Libras: ' + demoPhraseLabel()"
              />
              <div class="sb-demo-thumb-footer">
                <div class="sb-demo-thumb-meta">
                  <span class="sb-beta-tag">Demonstração em Libras</span>
                  <strong class="sb-demo-thumb-phrase">“{{ demoPhraseLabel() }}”</strong>
                </div>
                <button
                  type="button"
                  class="sb-btn sb-btn-primary"
                  data-testid="fallback-demo-btn"
                  (click)="requestDefaultDemo.emit()"
                >
                  Reproduzir exemplo
                </button>
              </div>
            </div>
          }
        </div>
      }
    </div>
  `,
  styles: [
    `
      .sb-avatar-host {
        position: relative;
        width: 100%;
        display: flex;
        flex-direction: column;
        --stage-height: clamp(270px, 40vh, 500px);
        background-color: var(--sb-bg-stage);
        border: 1px solid var(--sb-border-subtle);
        border-radius: var(--sb-radius-md);
        overflow: hidden;
        transition: border-color 180ms ease;
      }

      .sb-avatar-playing {
        border-color: var(--sb-state-playing);
      }

      .sb-avatar-unavailable {
        border-color: var(--sb-border-strong);
      }

      .sb-avatar-compact {
        --stage-height: 210px;
      }

      .sb-canvas-host {
        width: 100%;
        height: var(--stage-height);
        overflow: hidden;
      }

      .sb-avatar-host:has(.sb-unavailable-overlay) .sb-canvas-host {
        position: absolute;
        visibility: hidden;
      }

      .sb-stage-top-bar {
        order: -1;
        padding: 10px 12px 0;
        flex-wrap: wrap;
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
        pointer-events: none;
        z-index: 3;
      }

      .sb-stage-pill,
      .sb-queue-pill {
        padding: 4px 10px;
        border-radius: 6px;
        border: 1px solid var(--sb-border-subtle);
        background-color: var(--sb-bg-canvas);
        color: var(--sb-text-secondary);
        font-size: 0.82rem;
        font-weight: 600;
      }

      .sb-stage-pill-playing {
        border-color: var(--sb-state-playing);
        color: var(--sb-state-playing);
      }

      .sb-stage-pill-loading {
        border-color: var(--sb-state-loading);
        color: var(--sb-state-loading);
      }

      .sb-stage-pill-unavailable {
        border-color: var(--sb-border-strong);
        color: var(--sb-text-secondary);
      }

      .sb-stage-actions {
        order: 2;
        padding: 10px 12px;
        justify-content: center;
        display: flex;
        flex-wrap: wrap;
        gap: 6px;
        z-index: 3;
      }

      .adjustments {
        display: flex;
        justify-content: center;
        gap: 6px;
        flex-wrap: wrap;
        flex-basis: 100%;
      }
      :host-context(:fullscreen) .sb-avatar-host:not(.sb-avatar-compact) {
        --stage-height: clamp(220px, calc(100dvh - 310px), 990px);
      }
      :host-context(:fullscreen) .sb-libras-video {
        max-height: max(200px, calc(100dvh - 360px));
      }
      .sb-stage-tool-btn {
        min-height: 48px;
        padding: 6px 12px;
        border-radius: var(--sb-radius-sm);
        border: 1px solid var(--sb-border-subtle);
        background-color: var(--sb-bg-surface);
        color: var(--sb-text-primary);
        font-size: 0.82rem;
        font-weight: 600;
        cursor: pointer;

        &:hover:not(:disabled) {
          border-color: var(--sb-border-strong);
          background-color: var(--sb-bg-elevated);
        }

        &[aria-pressed='true'] {
          border-color: var(--sb-accent);
          color: var(--sb-accent);
        }

        &:disabled {
          opacity: 0.5;
          cursor: not-allowed;
        }
      }

      .sb-playback-error {
        position: absolute;
        left: 12px;
        right: 12px;
        top: 46px;
        z-index: 4;
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
        padding: 8px 12px;
        border-radius: 8px;
        border: 1px solid var(--sb-tutor-error);
        background-color: var(--sb-error-bg);
        color: var(--sb-text-primary);
        font-size: 0.8125rem;
      }

      .sb-error-dismiss {
        min-height: 32px;
        padding: 4px 10px;
        border-radius: 6px;
        border: 1px solid var(--sb-border-subtle);
        background-color: var(--sb-bg-elevated);
        color: var(--sb-text-primary);
        font-size: 0.82rem;
        font-weight: 600;
        cursor: pointer;
      }

      .sb-stage-overlay {
        position: absolute;
        inset: 0;
        z-index: 2;
        display: flex;
        flex-direction: column;
        align-items: center;
        justify-content: center;
        text-align: center;
        gap: 8px;
        padding: 20px;
        background-color: var(--sb-bg-stage);
      }

      .sb-unavailable-overlay {
        position: static;
        padding: 12px;
      }

      .sb-video-fallback-wrap {
        height: auto;
        padding: 0;
      }

      .sb-libras-video {
        flex: none;
        max-width: 100%;
      }

      .sb-skeleton-silhouette {
        width: 68px;
        height: 68px;
        border-radius: 999px;
        border: 2px solid var(--sb-border-strong);
        background-color: var(--sb-bg-elevated);
      }

      .sb-overlay-title {
        margin: 0;
        font-size: 1rem;
        font-weight: 700;
        color: var(--sb-text-primary);
      }

      .sb-overlay-sub {
        margin: 0;
        max-width: 42ch;
        font-size: 0.875rem;
        color: var(--sb-text-secondary);
      }

      .sb-retry-btn {
        margin-top: 6px;
      }

      .sb-demo-thumb-card {
        width: min(100%, 480px);
        border-radius: var(--sb-radius-sm);
        border: 1px solid var(--sb-border-strong);
        background-color: var(--sb-bg-surface);
        overflow: hidden;
        display: flex;
        flex-direction: column;
        text-align: left;
      }

      .sb-demo-thumb-img {
        width: 100%;
        aspect-ratio: 16 / 9;
        max-height: 220px;
        object-fit: cover;
        display: block;
        background-color: var(--sb-bg-canvas);
      }

      .sb-demo-thumb-footer {
        display: flex;
        flex-wrap: wrap;
        align-items: center;
        justify-content: space-between;
        gap: 10px;
        padding: 10px 14px;
        border-top: 1px solid var(--sb-border-subtle);
      }

      .sb-demo-thumb-meta {
        display: flex;
        flex-direction: column;
        align-items: flex-start;
        gap: 4px;
      }

      .sb-demo-thumb-phrase {
        font-size: 0.9375rem;
        color: var(--sb-text-primary);
      }

      .sb-fallback-examples-row {
        display: flex;
        flex-wrap: wrap;
        justify-content: center;
        gap: 8px;
        margin-top: 6px;
      }

      @media (max-width: 900px) {
        .sb-avatar-host:not(.sb-avatar-compact) {
          --stage-height: clamp(245px, 40dvh, 380px);
        }
        .sb-stage-actions {
          padding-inline: 6px;
        }
        .sb-stage-tool-btn {
          padding-inline: 7px;
        }
      }
      @media (max-width: 369px) {
        .sb-stage-actions:has(> button:nth-of-type(4)) > button {
          flex: 1 1 42%;
        }
      }

      @media (max-height: 560px) {
        .sb-avatar-host:not(.sb-avatar-compact) {
          --stage-height: 200px;
        }
      }
    `,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AvatarViewerComponent implements AfterViewInit, OnDestroy {
  private readonly ngZone = inject(NgZone);
  private readonly canvasHost = viewChild<ElementRef<HTMLDivElement>>('canvasHost');
  private readonly fallbackVideoRef = viewChild<ElementRef<HTMLVideoElement>>('fallbackVideo');

  readonly stopRequested = output<void>();
  readonly videoPlaying = signal(false);
  readonly adjusting = signal(false);
  readonly compact = input(false);
  readonly focusFraming = input<AvatarFramingMode>('default');
  readonly fallbackVideoUrl = input<string | null>(null);
  readonly fallbackCaptionVttUrl = input<string | null>(null);
  readonly fallbackPosterUrl = input<string | null>('assets/videos/libras/poster-banheiro.svg');
  readonly fallbackCoverageState = input<'idle' | 'covered' | 'uncovered'>('idle');
  readonly fallbackUncoveredKind = input<'phrase' | 'variant'>('phrase');
  readonly fallbackTargetLocale = input<string>('LIBRAS-BR');
  readonly isLocalDemo = input<boolean>(false);
  readonly demoPhraseLabel = input<string>('Olá, onde fica o banheiro?');
  readonly availableExamplePhrases = input<readonly string[]>([
    'Olá, onde fica o banheiro?',
    'Quero água, por favor',
    'Eu te ajudo',
  ]);
  readonly preferVideoDemo = input(false);
  readonly forceUnavailable = input(false);

  readonly isReady = signal(false);
  readonly isUnavailable = signal(false);
  readonly unavailableReason = signal<string | null>(null);
  readonly webglDiagnostic = signal('Inicializando contexto 3D...');
  readonly canRetryLoad = signal(false);
  readonly framesReceived = signal(0);
  readonly avatarFps = signal(0);
  readonly activeClipLabel = signal<string | null>(null);
  readonly playedClipsCount = signal(0);
  readonly totalQueuedClips = signal(0);
  readonly isPlayingQueue = signal(false);
  readonly playbackError = signal<string | null>(null);
  readonly activeBlendshapePeak = signal(0);
  readonly manualFraming = signal<AvatarFramingMode | null>(null);
  readonly playbackSpeed = signal<number>(1);
  private readonly lastPlayedItemsSignal = signal<readonly QueuedClipItem[]>([]);

  readonly showVideoFallback = computed(() => this.isUnavailable() || this.preferVideoDemo());

  readonly canRepeat = computed(
    () =>
      this.lastPlayedItemsSignal().length > 0 ||
      (this.showVideoFallback() &&
        this.fallbackCoverageState() === 'covered' &&
        Boolean(this.fallbackVideoUrl())),
  );

  readonly activeFraming = computed<AvatarFramingMode>(
    () => this.manualFraming() ?? this.focusFraming(),
  );

  readonly stageState = computed<AvatarStageState>(() => {
    if (!this.isReady()) {
      return 'loading';
    }
    if (this.isUnavailable()) {
      return 'unavailable';
    }
    if (this.isPlayingQueue() || Boolean(this.activeClipLabel())) {
      return 'playing';
    }
    return 'idle';
  });

  readonly stageStateBadgeText = computed<string>(() => {
    if (this.showVideoFallback() && this.fallbackCoverageState() === 'covered') {
      return this.isLocalDemo()
        ? 'Ilustração do piloto · sem validação'
        : 'Vídeo de exemplo em Libras';
    }
    if (this.preferVideoDemo() && !this.isUnavailable()) {
      return 'Demonstração em Libras';
    }
    switch (this.stageState()) {
      case 'loading':
        return 'Carregando avatar';
      case 'playing': {
        const clip = this.activeClipLabel();
        return clip ? `Reproduzindo · ${clip}` : 'Reproduzindo';
      }
      case 'unavailable':
        return 'Avatar 3D indisponível';
      default:
        return this.totalQueuedClips() > 0 && this.playedClipsCount() === this.totalQueuedClips()
          ? 'Sequência concluída'
          : 'Aguardando frase';
    }
  });

  readonly displayQueueStep = computed(() =>
    Math.min(this.totalQueuedClips(), this.playedClipsCount() + 1),
  );

  readonly fpsChanged = output<number>();
  readonly activeClipChanged = output<string | null>();
  readonly playedCountChanged = output<number>();
  readonly stageStateChanged = output<AvatarStageState>();
  readonly webglDiagnosticChanged = output<string>();
  readonly requestDefaultDemo = output<void>();
  readonly requestExamplePhrase = output<string>();

  private readonly queueController = new AnimationQueueController();
  private readonly clipLoader = new GLTFLoader();
  private readonly clipCache = new Map<string, Promise<THREE.AnimationClip>>();
  private readonly cleanupTimers = new Set<number>();

  private renderer: THREE.WebGLRenderer | null = null;
  private scene: THREE.Scene | null = null;
  private camera: THREE.PerspectiveCamera | null = null;
  private controls: OrbitControls | null = null;
  private avatarRoot: THREE.Object3D | null = null;
  private handClearance: AvatarHandClearance | null = null;
  private mixer: THREE.AnimationMixer | null = null;
  private rafId: number | null = null;
  private resizeObserver: ResizeObserver | null = null;
  private isWebGlUnavailable = false;
  private hasPendingModelStart = false;
  private hasCompletedClipSequence = false;
  private contextLostListener: ((ev: Event) => void) | null = null;
  private contextRestoredListener: (() => void) | null = null;

  private playbackEpoch = 0;
  private currentAction: THREE.AnimationAction | null = null;
  private currentItem: QueuedClipItem | null = null;
  private currentClipCounted = false;
  private transitionInFlight = false;
  private mixerFinishedListener: ((event: { action: THREE.AnimationAction }) => void) | null = null;

  private readonly bones = new Map<string, THREE.Bone>();
  private readonly morphMeshes: THREE.Mesh[] = [];
  private currentTarget: LeftArmPoseTarget = getNeutralLeftArmPose();
  private readonly frameIntervals: number[] = [];
  private lastFrameTimestamp = 0;

  private readonly targetQuatTmp = new THREE.Quaternion();
  private readonly fingerEulerTmp = new THREE.Euler();

  constructor() {
    effect(() => {
      this.stageStateChanged.emit(this.stageState());
    });

    effect(() => {
      this.webglDiagnosticChanged.emit(this.webglDiagnostic());
    });

    effect(() => {
      const framing = this.activeFraming();
      const isCompact = this.compact();
      this.applyCameraFraming(framing, isCompact);
    });
  }

  onSelectAvailableExample(phrase: string): void {
    this.requestExamplePhrase.emit(phrase);
  }

  autoplayFallbackVideo(): void {
    queueMicrotask(() => {
      const videoEl = this.fallbackVideoRef()?.nativeElement;
      if (videoEl) {
        videoEl.currentTime = 0;
        videoEl.playbackRate = this.playbackSpeed();
        void videoEl.play().catch(() => undefined);
      }
    });
  }

  ngAfterViewInit(): void {
    this.bootstrapScene();
  }

  ngOnDestroy(): void {
    this.disposeSceneResources();
  }

  retryLoadAvatar(): void {
    this.disposeSceneResources();
    this.isReady.set(false);
    this.isUnavailable.set(false);
    this.unavailableReason.set(null);
    this.canRetryLoad.set(false);
    this.isWebGlUnavailable = false;
    this.bootstrapScene();
  }

  toggleFocusFraming(): void {
    const next: AvatarFramingMode =
      this.activeFraming() === 'hands-face' ? 'default' : 'hands-face';
    this.manualFraming.set(next);
  }

  refreshLayout(): void {
    const hostEl = this.canvasHost()?.nativeElement;
    if (!hostEl || !this.camera || !this.renderer) {
      return;
    }
    const w = Math.max(200, hostEl.clientWidth);
    const h = Math.max(180, hostEl.clientHeight);
    this.camera.aspect = w / h;
    this.camera.updateProjectionMatrix();
    this.renderer.setSize(w, h, false);
  }

  resetCamera(): void {
    this.manualFraming.set(null);
    this.applyCameraFraming(this.activeFraming(), this.compact());
  }

  toggleSlowMotion(): void {
    const nextSpeed = this.playbackSpeed() < 1 ? 1 : 0.55;
    this.playbackSpeed.set(nextSpeed);
    if (this.currentAction) {
      this.currentAction.setEffectiveTimeScale(nextSpeed);
    }
    const videoEl = this.fallbackVideoRef()?.nativeElement;
    if (videoEl) {
      videoEl.playbackRate = nextSpeed;
    }
  }

  repeatLastSequence(): void {
    const videoEl = this.fallbackVideoRef()?.nativeElement;
    if (this.showVideoFallback() && videoEl) {
      videoEl.currentTime = 0;
      videoEl.playbackRate = this.playbackSpeed();
      void videoEl.play().catch(() => undefined);
      return;
    }

    const last = this.lastPlayedItemsSignal();
    if (last.length > 0) {
      this.playSequence(last);
    }
  }

  zoomBy(deltaDistance: number): void {
    if (!this.camera) {
      return;
    }

    const target = this.controls?.target ?? new THREE.Vector3(0, 1.26, 0.04);
    const offset = this.camera.position.clone().sub(target);
    const currentDist = offset.length();
    if (currentDist < 0.01) {
      return;
    }

    const nextDist = THREE.MathUtils.clamp(currentDist + deltaDistance, 0.95, 2.55);
    offset.normalize().multiplyScalar(nextDist);
    this.camera.position.copy(target).add(offset);
    this.camera.lookAt(target);
    this.controls?.update();
  }

  clearPlaybackError(): void {
    this.playbackError.set(null);
  }

  applyEcho(echo: HolisticEchoDto): void {
    this.framesReceived.update((count) => count + 1);
    this.hasCompletedClipSequence = false;

    if (this.mixer && !this.isPlayingQueue()) {
      this.mixer.stopAllAction();
      this.currentAction = null;
    }

    if (echo.hasLeftHand && echo.leftHandWorldLandmarks.length >= 63) {
      this.currentTarget = mapLeftHandEchoToPoseTarget(echo.leftHandWorldLandmarks);
    }

    if (echo.faceBlendshapes.length > 0) {
      this.applyBlendshapes(echo.faceBlendshapes);
    }
  }

  applyLocalHolisticFrame(payload: {
    sessionId: string;
    timestampMs: number;
    leftHandWorldLandmarks: readonly number[];
    faceBlendshapes: readonly number[];
  }): void {
    this.applyEcho({
      sessionId: payload.sessionId,
      clientTimestampMs: payload.timestampMs,
      serverTimestampMs: Date.now(),
      frameSequence: this.framesReceived() + 1,
      hasLeftHand: payload.leftHandWorldLandmarks.length >= 63,
      leftHandWorldLandmarks: [...payload.leftHandWorldLandmarks],
      faceBlendshapes: [...payload.faceBlendshapes],
    });
  }

  pulseTestLeftHand(): void {
    const syntheticHand = new Array<number>(63).fill(0);
    syntheticHand[0] = 0.15;
    syntheticHand[1] = -0.35;
    syntheticHand[5 * 3] = 0.15;
    syntheticHand[5 * 3 + 1] = -0.4;
    syntheticHand[8 * 3] = 0.15;
    syntheticHand[8 * 3 + 1] = -0.52;

    this.applyEcho({
      sessionId: 'manual-pulse',
      clientTimestampMs: Date.now(),
      serverTimestampMs: Date.now(),
      frameSequence: this.framesReceived() + 1,
      hasLeftHand: true,
      leftHandWorldLandmarks: syntheticHand,
      faceBlendshapes: [],
    });
  }

  playSequence(items: readonly QueuedClipItem[]): void {
    const epoch = ++this.playbackEpoch;
    this.resetActivePlaybackState();
    this.queueController.replaceQueue(items);
    this.lastPlayedItemsSignal.set([...items]);
    this.totalQueuedClips.set(items.length);
    this.playedClipsCount.set(0);
    this.playedCountChanged.emit(0);
    this.playbackError.set(null);

    if (items.length === 0) {
      this.isPlayingQueue.set(false);
      this.activeClipLabel.set(null);
      this.activeClipChanged.emit(null);
      return;
    }

    this.hasCompletedClipSequence = false;
    this.isPlayingQueue.set(true);

    if (this.isWebGlUnavailable || this.isUnavailable() || this.preferVideoDemo()) {
      const firstLabel = items[0]?.label ?? null;
      this.activeClipLabel.set(firstLabel);
      this.activeClipChanged.emit(firstLabel);
      this.isPlayingQueue.set(false);
      return;
    }

    if (!this.mixer) {
      this.hasPendingModelStart = true;
      return;
    }

    this.hasPendingModelStart = false;
    this.transitionInFlight = true;
    void this.advanceQueue(epoch);
  }

  stopSequence(): void {
    this.videoPlaying.set(false);
    this.totalQueuedClips.set(0);
    this.playbackEpoch++;
    this.hasPendingModelStart = false;
    this.queueController.clear();
    this.resetActivePlaybackState();
    this.currentTarget = getNeutralLeftArmPose();
    this.isPlayingQueue.set(false);
    this.activeClipLabel.set(null);
    this.activeClipChanged.emit(null);
    this.applyBlendshapes(mapFacialExpressionHintToBlendshapes('NEUTRAL'));
    const videoEl = this.fallbackVideoRef()?.nativeElement;
    if (videoEl) {
      videoEl.pause();
    }
  }

  private bootstrapScene(): void {
    const hostEl = this.canvasHost()?.nativeElement;
    const disabledByQuery =
      typeof window !== 'undefined' &&
      new URLSearchParams(window.location.search).get('webgl') === '0';
    if (
      !hostEl ||
      typeof WebGLRenderingContext === 'undefined' ||
      disabledByQuery ||
      this.forceUnavailable()
    ) {
      this.isWebGlUnavailable = true;
      this.isUnavailable.set(true);
      this.canRetryLoad.set(false);
      this.webglDiagnostic.set(
        disabledByQuery ? 'Desativado por parâmetro (?webgl=0)' : 'Indisponível neste navegador',
      );
      this.unavailableReason.set(
        'Visualização 3D indisponível neste dispositivo. As frases cobertas usam vídeo em Libras.',
      );
      this.isReady.set(true);
      return;
    }

    try {
      this.initThreeScene(hostEl);
    } catch {
      this.isWebGlUnavailable = true;
      this.isUnavailable.set(true);
      this.canRetryLoad.set(true);
      this.webglDiagnostic.set('Indisponível neste navegador');
      this.unavailableReason.set(
        'Não foi possível iniciar o avatar 3D neste navegador. Você pode usar os vídeos em Libras.',
      );
      this.isReady.set(true);
    }
  }

  private disposeSceneResources(): void {
    this.playbackEpoch++;
    this.queueController.clear();
    for (const timerId of this.cleanupTimers) {
      window.clearTimeout(timerId);
    }
    this.cleanupTimers.clear();

    if (this.mixer && this.mixerFinishedListener) {
      this.mixer.removeEventListener('finished', this.mixerFinishedListener);
      this.mixerFinishedListener = null;
    }
    this.mixer?.stopAllAction();
    this.mixer = null;
    this.clipCache.clear();
    this.handClearance?.restore();
    this.handClearance = null;
    this.bones.clear();
    this.morphMeshes.length = 0;

    if (this.rafId !== null) {
      cancelAnimationFrame(this.rafId);
      this.rafId = null;
    }

    if (this.renderer?.domElement) {
      if (this.contextLostListener) {
        this.renderer.domElement.removeEventListener('webglcontextlost', this.contextLostListener);
      }
      if (this.contextRestoredListener) {
        this.renderer.domElement.removeEventListener(
          'webglcontextrestored',
          this.contextRestoredListener,
        );
      }
      this.renderer.domElement.remove();
    }
    this.contextLostListener = null;
    this.contextRestoredListener = null;

    this.controls?.dispose();
    this.controls = null;
    this.resizeObserver?.disconnect();
    this.resizeObserver = null;
    this.renderer?.dispose();
    this.renderer = null;
    this.scene = null;
    this.camera = null;
    this.avatarRoot = null;
  }

  private applyCameraFraming(framing: AvatarFramingMode, isCompact: boolean): void {
    if (!this.camera) {
      return;
    }

    if (framing === 'hands-face') {
      this.camera.position.set(0, 1.38, 1.48);
      this.controls?.target.set(0, 1.33, 0.04);
    } else if (isCompact) {
      this.camera.position.set(0, 1.36, 1.72);
      this.controls?.target.set(0, 1.29, 0.04);
    } else {
      this.camera.position.set(0, 1.36, 1.69);
      this.controls?.target.set(0, 1.3, 0.04);
    }

    const lookTarget = this.controls?.target ?? new THREE.Vector3(0, 1.26, 0.04);
    this.camera.lookAt(lookTarget);
    this.controls?.update();
  }

  private resetActivePlaybackState(): void {
    for (const timerId of this.cleanupTimers) {
      window.clearTimeout(timerId);
    }
    this.cleanupTimers.clear();
    this.mixer?.stopAllAction();
    this.currentAction = null;
    this.currentItem = null;
    this.currentClipCounted = false;
    this.transitionInFlight = false;
  }

  private async advanceQueue(epoch: number): Promise<void> {
    if (epoch !== this.playbackEpoch || !this.mixer) {
      return;
    }

    const nextItem = this.queueController.takeNext();
    if (!nextItem) {
      this.runInZone(() => this.finishQueue(epoch));
      return;
    }

    this.preloadNextClip();

    try {
      const baseClip = await this.loadAnimationClip(nextItem.clipUrl);
      if (epoch !== this.playbackEpoch || !this.mixer) {
        return;
      }

      const clipInstance = baseClip.clone();
      clipInstance.name = nextItem.id;

      const nextAction = this.mixer.clipAction(clipInstance);
      nextAction.reset();
      nextAction.enabled = true;
      nextAction.setEffectiveTimeScale(this.playbackSpeed());
      nextAction.setEffectiveWeight(1);
      nextAction.setLoop(THREE.LoopOnce, 1);
      nextAction.clampWhenFinished = true;
      nextAction.play();

      const previousAction = this.currentAction;
      if (previousAction && previousAction !== nextAction) {
        const fadeSeconds = Math.min(
          nextItem.crossFadeSeconds,
          Math.max(0.05, clipInstance.duration * 0.45),
        );
        previousAction.crossFadeTo(nextAction, fadeSeconds, false);
        const staleClip = previousAction.getClip();
        const timerId = window.setTimeout(
          () => {
            this.cleanupTimers.delete(timerId);
            if (this.mixer && this.currentAction !== previousAction) {
              previousAction.stop();
              this.mixer.uncacheAction(staleClip);
              this.mixer.uncacheClip(staleClip);
            }
          },
          Math.ceil(fadeSeconds * 1000) + 120,
        );
        this.cleanupTimers.add(timerId);
      }

      this.currentAction = nextAction;
      this.currentItem = nextItem;
      this.currentClipCounted = false;
      this.transitionInFlight = false;

      const cueBlendshapes =
        nextItem.liveBlendshapes && nextItem.liveBlendshapes.length > 0
          ? nextItem.liveBlendshapes
          : mapFacialExpressionHintToBlendshapes(nextItem.facialExpressionHint);
      this.applyBlendshapes(cueBlendshapes);

      this.runInZone(() => {
        if (epoch !== this.playbackEpoch) {
          return;
        }
        this.activeClipLabel.set(nextItem.label);
        this.activeClipChanged.emit(nextItem.label);
      });
    } catch {
      this.runInZone(() => {
        if (epoch !== this.playbackEpoch) {
          return;
        }
        this.playbackError.set(`Não foi possível reproduzir o sinal '${nextItem.label}'.`);
        this.finishQueue(epoch);
      });
    }
  }

  private finishQueue(epoch: number): void {
    if (epoch !== this.playbackEpoch) {
      return;
    }

    this.markCurrentClipPlayed();
    this.transitionInFlight = false;
    this.hasCompletedClipSequence = true;
    this.currentTarget = getNeutralLeftArmPose();
    this.isPlayingQueue.set(false);
    this.activeClipLabel.set(null);
    this.activeClipChanged.emit(null);
    this.applyBlendshapes(mapFacialExpressionHintToBlendshapes('NEUTRAL'));
  }

  private markCurrentClipPlayed(): void {
    if (!this.currentItem || this.currentClipCounted) {
      return;
    }

    this.currentClipCounted = true;
    const nextCount = this.playedClipsCount() + 1;
    this.playedClipsCount.set(nextCount);
    this.playedCountChanged.emit(nextCount);
  }

  private preloadNextClip(): void {
    const upcoming = this.queueController.peekNext();
    if (upcoming) {
      void this.loadAnimationClip(upcoming.clipUrl).catch(() => undefined);
    }
  }

  private loadAnimationClip(clipUrl: string): Promise<THREE.AnimationClip> {
    const cached = this.clipCache.get(clipUrl);
    if (cached) {
      return cached;
    }

    const promise = this.clipLoader.loadAsync(clipUrl).then((gltf) => {
      const clip = gltf.animations[0];
      if (!clip) {
        throw new Error(`GLB '${clipUrl}' does not contain animation tracks.`);
      }
      return clip;
    });

    this.clipCache.set(clipUrl, promise);
    promise.catch(() => {
      if (this.clipCache.get(clipUrl) === promise) {
        this.clipCache.delete(clipUrl);
      }
    });

    return promise;
  }

  private createResilientRenderer(): THREE.WebGLRenderer {
    try {
      return new THREE.WebGLRenderer({
        alpha: true,
        antialias: true,
        powerPreference: 'high-performance',
      });
    } catch {
      return new THREE.WebGLRenderer({ alpha: true, antialias: false });
    }
  }

  private initThreeScene(hostEl: HTMLDivElement): void {
    const width = Math.max(320, hostEl.clientWidth || 560);
    const height = Math.max(320, hostEl.clientHeight || 460);

    const scene = new THREE.Scene();
    this.scene = scene;

    const camera = new THREE.PerspectiveCamera(34, width / height, 0.1, 20);
    this.camera = camera;

    const renderer = this.createResilientRenderer();
    renderer.setSize(width, height, false);
    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.06;
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    renderer.domElement.style.display = 'block';
    renderer.domElement.style.width = '100%';
    renderer.domElement.style.height = '100%';
    hostEl.appendChild(renderer.domElement);
    this.renderer = renderer;

    this.contextLostListener = (event: Event) => {
      event.preventDefault();
      this.runInZone(() => {
        this.isUnavailable.set(true);
        this.canRetryLoad.set(true);
        this.webglDiagnostic.set('Contexto 3D interrompido');
        this.unavailableReason.set('A visualização 3D foi interrompida pelo navegador.');
      });
    };
    this.contextRestoredListener = () => {
      this.runInZone(() => {
        if (this.avatarRoot) {
          this.isUnavailable.set(false);
          this.unavailableReason.set(null);
        }
      });
    };
    renderer.domElement.addEventListener('webglcontextlost', this.contextLostListener);
    renderer.domElement.addEventListener('webglcontextrestored', this.contextRestoredListener);

    const controls = new OrbitControls(camera, renderer.domElement);
    controls.enableDamping = true;
    controls.dampingFactor = 0.08;
    controls.enablePan = false;
    controls.minDistance = 0.95;
    controls.maxDistance = 2.6;
    controls.minPolarAngle = Math.PI * 0.28;
    controls.maxPolarAngle = Math.PI * 0.56;
    this.controls = controls;
    this.applyCameraFraming(this.activeFraming(), this.compact());

    scene.add(new THREE.HemisphereLight(0xe2e8f0, 0x1e293b, 1.2));

    const keyLight = new THREE.DirectionalLight(0xfff7ed, 1.48);
    keyLight.position.set(1.4, 2.2, 2.1);
    scene.add(keyLight);

    const fillLight = new THREE.DirectionalLight(0x93c5fd, 0.58);
    fillLight.position.set(-1.8, 1.4, 1.5);
    scene.add(fillLight);

    const rimLight = new THREE.DirectionalLight(0x38bdf8, 0.65);
    rimLight.position.set(0.0, 2.0, -2.0);
    scene.add(rimLight);

    if (!this.compact()) {
      const stageDisc = new THREE.Mesh(
        new THREE.CircleGeometry(0.85, 48),
        new THREE.MeshBasicMaterial({ color: 0x1e2d3d, transparent: true, opacity: 0.65 }),
      );
      stageDisc.rotation.x = -Math.PI / 2;
      stageDisc.position.y = 0.01;
      scene.add(stageDisc);
    }

    if (typeof ResizeObserver !== 'undefined') {
      this.resizeObserver = new ResizeObserver(() => {
        this.refreshLayout();
      });
      this.resizeObserver.observe(hostEl);
    }

    const loader = new GLTFLoader();
    loader.load(
      'assets/avatars/brunette-t.glb',
      (gltf) => {
        gltf.scene.traverse((obj) => {
          if (obj instanceof THREE.Bone) {
            this.bones.set(obj.name, obj);
          }
          if (obj instanceof THREE.Mesh && obj.morphTargetDictionary && obj.morphTargetInfluences) {
            this.morphMeshes.push(obj);
          }
        });

        this.avatarRoot = gltf.scene;
        this.handClearance = new AvatarHandClearance(gltf.scene, (name) => this.findBone(name));
        const mixer = new THREE.AnimationMixer(gltf.scene);
        this.mixerFinishedListener = (event) => {
          if (
            event.action === this.currentAction &&
            this.isPlayingQueue() &&
            !this.transitionInFlight
          ) {
            this.transitionInFlight = true;
            this.runInZone(() => this.markCurrentClipPlayed());
            if (this.queueController.size > 0) {
              void this.advanceQueue(this.playbackEpoch);
            } else {
              this.runInZone(() => this.finishQueue(this.playbackEpoch));
            }
          }
        };
        mixer.addEventListener('finished', this.mixerFinishedListener);
        this.mixer = mixer;

        this.applyNeutralSignReadyPose();
        scene.add(gltf.scene);
        this.runInZone(() => {
          this.isUnavailable.set(false);
          this.unavailableReason.set(null);
          this.webglDiagnostic.set('Ativo (modelo 3D pronto)');
          this.isReady.set(true);
          if (this.hasPendingModelStart && this.isPlayingQueue()) {
            this.hasPendingModelStart = false;
            this.transitionInFlight = true;
            void this.advanceQueue(this.playbackEpoch);
          }
        });
      },
      undefined,
      () => {
        this.runInZone(() => {
          this.isUnavailable.set(true);
          this.canRetryLoad.set(true);
          this.webglDiagnostic.set('Contexto 3D ativo (modelo 3D indisponível)');
          this.unavailableReason.set(
            'Não foi possível carregar o modelo 3D do avatar. Você ainda pode ver os vídeos em Libras.',
          );
          this.isReady.set(true);
        });
      },
    );

    this.ngZone.runOutsideAngular(() => {
      const renderLoop = (now: number): void => {
        const deltaSeconds =
          this.lastFrameTimestamp > 0
            ? Math.min(Math.max((now - this.lastFrameTimestamp) / 1000, 0), 0.05)
            : 1 / 60;

        if (this.lastFrameTimestamp > 0) {
          this.frameIntervals.push(now - this.lastFrameTimestamp);
          if (this.frameIntervals.length > 30) {
            this.frameIntervals.shift();
          }
          if (this.frameIntervals.length % 10 === 0) {
            const fps = computeAverageFps(this.frameIntervals);
            this.runInZone(() => {
              this.avatarFps.set(fps);
              this.fpsChanged.emit(fps);
            });
          }
        }
        this.lastFrameTimestamp = now;

        this.handClearance?.restore();
        if (this.mixer && this.avatarRoot) {
          this.mixer.update(deltaSeconds);

          if (
            this.isPlayingQueue() &&
            this.currentAction &&
            this.currentItem &&
            !this.transitionInFlight &&
            this.queueController.size > 0
          ) {
            const duration = this.currentAction.getClip().duration;
            const remaining = duration - this.currentAction.time;
            const leadWindow = Math.min(
              this.currentItem.crossFadeSeconds,
              Math.max(0.05, duration * 0.45),
            );
            if (remaining <= leadWindow) {
              this.transitionInFlight = true;
              this.runInZone(() => this.markCurrentClipPlayed());
              void this.advanceQueue(this.playbackEpoch);
            }
          }
        }

        if (
          !this.isPlayingQueue() &&
          (!this.hasCompletedClipSequence || this.framesReceived() > 0)
        ) {
          this.smoothStepLimbs(0.24);
        } else if (!this.isPlayingQueue() && this.hasCompletedClipSequence) {
          this.smoothStepLimbs(0.14);
        }

        if (this.canvasHost()?.nativeElement.offsetParent !== null) {
          this.handClearance?.apply();
          controls.update();
          renderer.render(scene, camera);
        }
        this.rafId = requestAnimationFrame(renderLoop);
      };

      this.rafId = requestAnimationFrame(renderLoop);
    });
  }

  private findBone(suffix: string): THREE.Bone | undefined {
    return this.bones.get(suffix) ?? this.bones.get(`mixamorig${suffix}`);
  }

  private applyNeutralSignReadyPose(): void {
    const neutral = getNeutralLeftArmPose();
    const leftQ = solveLimbQuaternions('left', neutral);
    const rightQ = solveLimbQuaternions('right', neutral);

    this.findBone('LeftArm')?.quaternion.set(...leftQ.arm);
    this.findBone('LeftForeArm')?.quaternion.set(...leftQ.foreArm);
    this.findBone('LeftHand')?.quaternion.set(...leftQ.hand);

    this.findBone('RightArm')?.quaternion.set(...rightQ.arm);
    this.findBone('RightForeArm')?.quaternion.set(...rightQ.foreArm);
    this.findBone('RightHand')?.quaternion.set(...rightQ.hand);

    this.applyFingerFlexion('LeftHand', neutral.indexCurlZ, 1);
    this.applyFingerFlexion('RightHand', neutral.indexCurlZ, 1);
  }

  private smoothStepLimbs(alpha: number): void {
    const leftQ = solveLimbQuaternions('left', this.currentTarget);
    const rightQ = solveLimbQuaternions('right', getNeutralLeftArmPose());

    this.slerpBone('LeftArm', leftQ.arm, alpha);
    this.slerpBone('LeftForeArm', leftQ.foreArm, alpha);
    this.slerpBone('LeftHand', leftQ.hand, alpha);

    this.slerpBone('RightArm', rightQ.arm, alpha);
    this.slerpBone('RightForeArm', rightQ.foreArm, alpha);
    this.slerpBone('RightHand', rightQ.hand, alpha);

    this.applyFingerFlexion('LeftHand', this.currentTarget.indexCurlZ, alpha);
  }

  private slerpBone(
    boneSuffix: string,
    q: readonly [number, number, number, number],
    alpha: number,
  ): void {
    const bone = this.findBone(boneSuffix);
    if (!bone) {
      return;
    }

    this.targetQuatTmp.set(q[0], q[1], q[2], q[3]);
    bone.quaternion.slerp(this.targetQuatTmp, alpha);
  }

  private applyFingerFlexion(handPrefix: string, indexCurlRad: number, alpha: number): void {
    const index1 = this.findBone(`${handPrefix}Index1`);
    const index2 = this.findBone(`${handPrefix}Index2`);
    const index3 = this.findBone(`${handPrefix}Index3`);

    if (index1 && index2 && index3) {
      this.slerpEulerX(index1, indexCurlRad * 0.85, alpha);
      this.slerpEulerX(index2, indexCurlRad * 1.0, alpha);
      this.slerpEulerX(index3, indexCurlRad * 0.72, alpha);
    }

    for (const finger of ['Middle', 'Ring', 'Pinky']) {
      const f1 = this.findBone(`${handPrefix}${finger}1`);
      const f2 = this.findBone(`${handPrefix}${finger}2`);
      const f3 = this.findBone(`${handPrefix}${finger}3`);
      if (f1 && f2 && f3) {
        this.slerpEulerX(f1, 0.34, alpha);
        this.slerpEulerX(f2, 0.4, alpha);
        this.slerpEulerX(f3, 0.28, alpha);
      }
    }
  }

  private slerpEulerX(bone: THREE.Bone, angleX: number, alpha: number): void {
    this.fingerEulerTmp.set(angleX, 0, 0, 'XYZ');
    this.targetQuatTmp.setFromEuler(this.fingerEulerTmp);
    if (alpha >= 1) {
      bone.quaternion.copy(this.targetQuatTmp);
    } else {
      bone.quaternion.slerp(this.targetQuatTmp, alpha);
    }
  }

  applyLiveBlendshapes(blendshapes: readonly number[]): void {
    this.applyBlendshapes(blendshapes);
  }

  private applyBlendshapes(blendshapes: readonly number[]): void {
    let peak = 0;
    for (let i = 0; i < ARKIT_52_BLENDSHAPES.length && i < blendshapes.length; i++) {
      const value = blendshapes[i] ?? 0;
      const clamped = Number.isFinite(value) ? THREE.MathUtils.clamp(value, 0, 1) : 0;
      if (clamped > peak) {
        peak = clamped;
      }
    }
    const roundedPeak = Number(peak.toFixed(3));
    if (this.activeBlendshapePeak() !== roundedPeak) {
      this.runInZone(() => {
        this.activeBlendshapePeak.set(roundedPeak);
      });
    }

    for (const mesh of this.morphMeshes) {
      const dict = mesh.morphTargetDictionary;
      const influences = mesh.morphTargetInfluences;
      if (!dict || !influences) {
        continue;
      }

      for (let i = 0; i < ARKIT_52_BLENDSHAPES.length && i < blendshapes.length; i++) {
        const name = ARKIT_52_BLENDSHAPES[i];
        const targetIndex = dict[name];
        if (targetIndex !== undefined) {
          const value = blendshapes[i] ?? 0;
          influences[targetIndex] = Number.isFinite(value) ? THREE.MathUtils.clamp(value, 0, 1) : 0;
        }
      }
    }
  }

  private runInZone(fn: () => void): void {
    this.ngZone.run(fn);
  }
}
