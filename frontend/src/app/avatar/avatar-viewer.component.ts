import {
  AfterViewInit,
  ChangeDetectionStrategy,
  Component,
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
} from './left-hand-kinematics';

@Component({
  selector: 'sb-avatar-viewer',
  standalone: true,
  template: `
    <div
      class="sb-avatar-host"
      [class.sb-avatar-compact]="compact()"
      data-testid="avatar-ready"
      [attr.data-ready]="isReady() ? 'true' : 'false'"
      [attr.data-blendshape-peak]="activeBlendshapePeak()"
    >
      <div
        #canvasHost
        class="sb-canvas-host"
        role="img"
        aria-label="Renderização 3D do avatar"
      ></div>
      @if (activeClipLabel(); as activeLabel) {
        <div class="sb-clip-pill" aria-hidden="true">Sinalizando: {{ activeLabel }}</div>
      }
      @if (!isReady()) {
        <p class="sb-loading-overlay">Carregando avatar 3D...</p>
      }
    </div>
  `,
  styles: [
    `
      .sb-avatar-host {
        position: relative;
        width: 100%;
        height: 460px;
        background-color: var(--sb-bg-surface);
        border-radius: var(--sb-radius-md);
        overflow: hidden;
      }

      .sb-avatar-compact {
        height: 210px;
      }

      .sb-canvas-host {
        width: 100%;
        height: 100%;
      }

      .sb-clip-pill {
        position: absolute;
        left: 12px;
        bottom: 12px;
        padding: 6px 12px;
        border-radius: 999px;
        border: 1px solid var(--sb-border-subtle);
        background-color: rgba(15, 17, 26, 0.88);
        color: var(--sb-accent);
        font-size: 0.8125rem;
        font-weight: 600;
        pointer-events: none;
      }

      .sb-loading-overlay {
        position: absolute;
        inset: 0;
        display: grid;
        place-items: center;
        margin: 0;
        color: var(--sb-text-secondary);
        background-color: rgba(24, 27, 40, 0.85);
      }
    `,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AvatarViewerComponent implements AfterViewInit, OnDestroy {
  private readonly ngZone = inject(NgZone);
  private readonly canvasHost = viewChild<ElementRef<HTMLDivElement>>('canvasHost');

  readonly compact = input(false);
  readonly isReady = signal(false);
  readonly framesReceived = signal(0);
  readonly avatarFps = signal(0);
  readonly activeClipLabel = signal<string | null>(null);
  readonly playedClipsCount = signal(0);
  readonly totalQueuedClips = signal(0);
  readonly isPlayingQueue = signal(false);
  readonly playbackError = signal<string | null>(null);
  readonly activeBlendshapePeak = signal(0);

  readonly fpsChanged = output<number>();
  readonly activeClipChanged = output<string | null>();
  readonly playedCountChanged = output<number>();

  private readonly queueController = new AnimationQueueController();
  private readonly clipLoader = new GLTFLoader();
  private readonly clipCache = new Map<string, Promise<THREE.AnimationClip>>();
  private readonly cleanupTimers = new Set<number>();

  private renderer: THREE.WebGLRenderer | null = null;
  private scene: THREE.Scene | null = null;
  private camera: THREE.PerspectiveCamera | null = null;
  private avatarRoot: THREE.Object3D | null = null;
  private mixer: THREE.AnimationMixer | null = null;
  private rafId: number | null = null;
  private resizeObserver: ResizeObserver | null = null;
  private isWebGlUnavailable = false;
  private hasPendingModelStart = false;
  private hasCompletedClipSequence = false;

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

  ngAfterViewInit(): void {
    const hostEl = this.canvasHost()?.nativeElement;
    if (!hostEl || typeof WebGLRenderingContext === 'undefined') {
      this.isWebGlUnavailable = true;
      this.isReady.set(true);
      return;
    }

    try {
      this.initThreeScene(hostEl);
    } catch {
      // Fallback gracefully in environments without WebGL context (e.g. jsdom unit tests)
      this.isWebGlUnavailable = true;
      this.isReady.set(true);
    }
  }

  ngOnDestroy(): void {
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

    if (this.rafId !== null) {
      cancelAnimationFrame(this.rafId);
      this.rafId = null;
    }
    this.resizeObserver?.disconnect();
    this.renderer?.dispose();
    this.renderer = null;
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

    if (this.isWebGlUnavailable) {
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
    this.playbackEpoch++;
    this.hasPendingModelStart = false;
    this.queueController.clear();
    this.resetActivePlaybackState();
    this.isPlayingQueue.set(false);
    this.activeClipLabel.set(null);
    this.activeClipChanged.emit(null);
    this.applyBlendshapes(mapFacialExpressionHintToBlendshapes('NEUTRAL'));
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

      // Clone cached AnimationClip so back-to-back repeated clips (e.g. double letters "LL")
      // obtain distinct AnimationAction instances for previousAction.crossFadeTo(nextAction).
      const clipInstance = baseClip.clone();
      clipInstance.name = nextItem.id;

      const nextAction = this.mixer.clipAction(clipInstance);
      nextAction.reset();
      nextAction.enabled = true;
      nextAction.setEffectiveTimeScale(1);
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
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      this.runInZone(() => {
        if (epoch !== this.playbackEpoch) {
          return;
        }
        this.playbackError.set(`Erro ao carregar clipe '${nextItem.label}': ${reason}`);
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

  private initThreeScene(hostEl: HTMLDivElement): void {
    const width = Math.max(320, hostEl.clientWidth || 560);
    const height = Math.max(320, hostEl.clientHeight || 460);

    const scene = new THREE.Scene();
    scene.background = new THREE.Color('#181B28');
    this.scene = scene;

    const camera = new THREE.PerspectiveCamera(35, width / height, 0.1, 20);
    camera.position.set(0, 1.35, 1.8);
    camera.lookAt(0, 1.25, 0);
    this.camera = camera;

    const renderer = new THREE.WebGLRenderer({ antialias: true });
    renderer.setSize(width, height);
    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
    hostEl.appendChild(renderer.domElement);
    this.renderer = renderer;

    // Three-point lighting
    const keyLight = new THREE.DirectionalLight(0xffffff, 2.2);
    keyLight.position.set(1.5, 2.5, 2.0);
    scene.add(keyLight);

    const fillLight = new THREE.DirectionalLight(0xa5b4fc, 1.0);
    fillLight.position.set(-2.0, 1.5, 1.5);
    scene.add(fillLight);

    const rimLight = new THREE.DirectionalLight(0x38bdf8, 1.2);
    rimLight.position.set(0.0, 2.2, -2.0);
    scene.add(rimLight);
    scene.add(new THREE.AmbientLight(0xffffff, 0.45));

    if (typeof ResizeObserver !== 'undefined') {
      this.resizeObserver = new ResizeObserver(() => {
        const w = Math.max(320, hostEl.clientWidth);
        const h = Math.max(320, hostEl.clientHeight);
        camera.aspect = w / h;
        camera.updateProjectionMatrix();
        renderer.setSize(w, h);
      });
      this.resizeObserver.observe(hostEl);
    }

    const loader = new GLTFLoader();
    loader.load(
      '/assets/avatars/brunette-t.glb',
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
          this.smoothStepLeftArm();
        }

        renderer.render(scene, camera);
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
    const leftArm = this.findBone('LeftArm');
    const leftForeArm = this.findBone('LeftForeArm');
    const rightArm = this.findBone('RightArm');
    const rightForeArm = this.findBone('RightForeArm');

    if (leftArm) {
      leftArm.rotation.x = neutral.shoulderFlexionX;
      leftArm.rotation.z = neutral.shoulderAbductionZ;
    }
    if (leftForeArm) {
      leftForeArm.rotation.y = neutral.elbowBendY;
    }
    if (rightArm) {
      rightArm.rotation.x = neutral.shoulderFlexionX;
      rightArm.rotation.z = -neutral.shoulderAbductionZ;
    }
    if (rightForeArm) {
      rightForeArm.rotation.y = -neutral.elbowBendY;
    }
  }

  private smoothStepLeftArm(): void {
    const alpha = 0.25;
    const leftArm = this.findBone('LeftArm');
    const leftForeArm = this.findBone('LeftForeArm');
    const index1 = this.findBone('LeftHandIndex1');
    const index2 = this.findBone('LeftHandIndex2');
    const index3 = this.findBone('LeftHandIndex3');

    if (leftArm) {
      leftArm.rotation.x = THREE.MathUtils.lerp(
        leftArm.rotation.x,
        this.currentTarget.shoulderFlexionX,
        alpha,
      );
      leftArm.rotation.z = THREE.MathUtils.lerp(
        leftArm.rotation.z,
        this.currentTarget.shoulderAbductionZ,
        alpha,
      );
    }

    if (leftForeArm) {
      leftForeArm.rotation.y = THREE.MathUtils.lerp(
        leftForeArm.rotation.y,
        this.currentTarget.elbowBendY,
        alpha,
      );
    }

    if (index1 && index2 && index3) {
      const targetCurl = this.currentTarget.indexCurlZ;
      index1.rotation.z = THREE.MathUtils.lerp(index1.rotation.z, targetCurl, alpha);
      index2.rotation.z = THREE.MathUtils.lerp(index2.rotation.z, targetCurl * 1.1, alpha);
      index3.rotation.z = THREE.MathUtils.lerp(index3.rotation.z, targetCurl * 0.8, alpha);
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
