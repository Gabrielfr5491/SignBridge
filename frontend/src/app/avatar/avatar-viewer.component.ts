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
      @if (!compact()) {
        <button
          type="button"
          class="sb-camera-reset-btn"
          aria-label="Centralizar câmera 3D"
          (click)="resetCamera()"
        >
          Centralizar câmera
        </button>
      }
      @if (playbackError(); as errMsg) {
        <div class="sb-playback-error" role="alert">
          <span>{{ errMsg }}</span>
          <button type="button" class="sb-error-dismiss" (click)="clearPlaybackError()">
            Fechar
          </button>
        </div>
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
        background-color: #111522;
        border-radius: var(--sb-radius-md);
        overflow: hidden;
      }

      .sb-avatar-compact {
        height: 210px;
      }

      .sb-canvas-host {
        width: 100%;
        height: 100%;
        overflow: hidden;
      }

      .sb-clip-pill {
        position: absolute;
        left: 12px;
        bottom: 12px;
        padding: 6px 12px;
        border-radius: 999px;
        border: 1px solid var(--sb-border-subtle);
        background-color: #0f111a;
        color: var(--sb-accent);
        font-size: 0.8125rem;
        font-weight: 600;
        pointer-events: none;
      }

      .sb-camera-reset-btn {
        position: absolute;
        right: 12px;
        bottom: 12px;
        padding: 6px 12px;
        border-radius: 999px;
        border: 1px solid var(--sb-border-subtle);
        background-color: #181b28;
        color: var(--sb-text-primary);
        font-size: 0.75rem;
        font-weight: 600;
        cursor: pointer;

        &:hover {
          border-color: var(--sb-accent);
        }

        &:focus-visible {
          outline: 2px solid var(--sb-accent);
          outline-offset: 2px;
        }
      }

      .sb-playback-error {
        position: absolute;
        left: 12px;
        right: 12px;
        top: 12px;
        display: flex;
        align-items: center;
        justify-content: space-between;
        gap: 8px;
        padding: 8px 12px;
        border-radius: 8px;
        border: 1px solid var(--sb-tutor-error);
        background-color: #2c151b;
        color: var(--sb-text-primary);
        font-size: 0.8125rem;
      }

      .sb-error-dismiss {
        padding: 4px 10px;
        border-radius: 6px;
        border: 1px solid var(--sb-border-subtle);
        background-color: #181b28;
        color: var(--sb-text-primary);
        font-size: 0.75rem;
        font-weight: 600;
        cursor: pointer;
      }

      .sb-loading-overlay {
        position: absolute;
        inset: 0;
        display: grid;
        place-items: center;
        margin: 0;
        color: var(--sb-text-secondary);
        background-color: #151927;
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
  private controls: OrbitControls | null = null;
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

  private readonly targetQuatTmp = new THREE.Quaternion();
  private readonly fingerEulerTmp = new THREE.Euler();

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
    this.controls?.dispose();
    this.controls = null;
    this.resizeObserver?.disconnect();
    this.renderer?.dispose();
    this.renderer = null;
  }

  resetCamera(): void {
    if (!this.camera) {
      return;
    }

    if (this.compact()) {
      this.camera.position.set(0, 1.34, 1.5);
      this.controls?.target.set(0, 1.28, 0.04);
    } else {
      this.camera.position.set(0, 1.32, 1.68);
      this.controls?.target.set(0, 1.24, 0.04);
    }
    this.camera.lookAt(this.controls ? this.controls.target : new THREE.Vector3(0, 1.24, 0.04));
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
    this.currentTarget = getNeutralLeftArmPose();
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

  private initThreeScene(hostEl: HTMLDivElement): void {
    const width = Math.max(320, hostEl.clientWidth || 560);
    const height = Math.max(320, hostEl.clientHeight || 460);

    const scene = new THREE.Scene();
    scene.background = new THREE.Color('#111522');
    this.scene = scene;

    const camera = new THREE.PerspectiveCamera(34, width / height, 0.1, 20);
    if (this.compact()) {
      camera.position.set(0, 1.34, 1.5);
      camera.lookAt(0, 1.28, 0.04);
    } else {
      camera.position.set(0, 1.32, 1.68);
      camera.lookAt(0, 1.24, 0.04);
    }
    this.camera = camera;

    const renderer = new THREE.WebGLRenderer({ antialias: true });
    renderer.setSize(width, height, false);
    renderer.setPixelRatio(Math.min(window.devicePixelRatio || 1, 2));
    renderer.toneMapping = THREE.ACESFilmicToneMapping;
    renderer.toneMappingExposure = 1.04;
    renderer.outputColorSpace = THREE.SRGBColorSpace;
    renderer.domElement.style.display = 'block';
    renderer.domElement.style.width = '100%';
    renderer.domElement.style.height = '100%';
    hostEl.appendChild(renderer.domElement);
    this.renderer = renderer;

    const controls = new OrbitControls(camera, renderer.domElement);
    controls.enableDamping = true;
    controls.dampingFactor = 0.08;
    controls.enablePan = false;
    controls.minDistance = 1.05;
    controls.maxDistance = 2.6;
    controls.minPolarAngle = Math.PI * 0.28;
    controls.maxPolarAngle = Math.PI * 0.56;
    controls.target.set(0, this.compact() ? 1.28 : 1.24, 0.04);
    controls.update();
    this.controls = controls;

    // Balanced studio lighting + ground stage disc
    scene.add(new THREE.HemisphereLight(0xe2e8f0, 0x1e293b, 1.15));

    const keyLight = new THREE.DirectionalLight(0xfff7ed, 1.45);
    keyLight.position.set(1.4, 2.2, 2.1);
    scene.add(keyLight);

    const fillLight = new THREE.DirectionalLight(0x93c5fd, 0.55);
    fillLight.position.set(-1.8, 1.4, 1.5);
    scene.add(fillLight);

    const rimLight = new THREE.DirectionalLight(0x38bdf8, 0.65);
    rimLight.position.set(0.0, 2.0, -2.0);
    scene.add(rimLight);

    if (!this.compact()) {
      const stageDisc = new THREE.Mesh(
        new THREE.CircleGeometry(0.85, 48),
        new THREE.MeshBasicMaterial({ color: 0x192033, transparent: true, opacity: 0.75 }),
      );
      stageDisc.rotation.x = -Math.PI / 2;
      stageDisc.position.y = 0.01;
      scene.add(stageDisc);

      const stageRing = new THREE.Mesh(
        new THREE.RingGeometry(0.54, 0.56, 48),
        new THREE.MeshBasicMaterial({
          color: 0x38bdf8,
          side: THREE.DoubleSide,
          transparent: true,
          opacity: 0.35,
        }),
      );
      stageRing.rotation.x = -Math.PI / 2;
      stageRing.position.y = 0.015;
      scene.add(stageRing);
    }

    if (typeof ResizeObserver !== 'undefined') {
      this.resizeObserver = new ResizeObserver(() => {
        const w = Math.max(200, hostEl.clientWidth);
        const h = Math.max(180, hostEl.clientHeight);
        camera.aspect = w / h;
        camera.updateProjectionMatrix();
        renderer.setSize(w, h, false);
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
          this.playbackError.set('Não foi possível carregar o modelo 3D brunette-t.glb.');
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
          this.smoothStepLimbs(0.24);
        } else if (!this.isPlayingQueue() && this.hasCompletedClipSequence) {
          this.smoothStepLimbs(0.14);
        }

        controls.update();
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
