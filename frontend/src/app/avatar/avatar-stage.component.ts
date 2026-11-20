import {
  AfterViewInit,
  ChangeDetectionStrategy,
  Component,
  ElementRef,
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
  getNeutralLeftArmPose,
  LeftArmPoseTarget,
  mapLeftHandEchoToPoseTarget,
} from './left-hand-kinematics';

@Component({
  selector: 'sb-avatar-stage',
  standalone: true,
  template: `
    <div
      class="sb-avatar-host"
      data-testid="avatar-ready"
      [attr.data-ready]="isReady() ? 'true' : 'false'"
    >
      <div #canvasHost class="sb-canvas-host" aria-label="Renderização 3D do avatar"></div>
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

      .sb-canvas-host {
        width: 100%;
        height: 100%;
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
export class AvatarStageComponent implements AfterViewInit, OnDestroy {
  private readonly canvasHost = viewChild<ElementRef<HTMLDivElement>>('canvasHost');

  readonly isReady = signal(false);
  readonly framesReceived = signal(0);
  readonly avatarFps = signal(0);
  readonly fpsChanged = output<number>();

  private renderer: THREE.WebGLRenderer | null = null;
  private scene: THREE.Scene | null = null;
  private camera: THREE.PerspectiveCamera | null = null;
  private rafId: number | null = null;
  private resizeObserver: ResizeObserver | null = null;

  private readonly bones = new Map<string, THREE.Bone>();
  private readonly morphMeshes: THREE.Mesh[] = [];
  private currentTarget: LeftArmPoseTarget = getNeutralLeftArmPose();
  private readonly frameIntervals: number[] = [];
  private lastFrameTimestamp = 0;

  ngAfterViewInit(): void {
    const hostEl = this.canvasHost()?.nativeElement;
    if (!hostEl || typeof WebGLRenderingContext === 'undefined') {
      this.isReady.set(true);
      return;
    }

    try {
      this.initThreeScene(hostEl);
    } catch {
      // Fallback gracefully in environments without WebGL context (e.g. jsdom unit tests)
      this.isReady.set(true);
    }
  }

  ngOnDestroy(): void {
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

        this.applyNeutralSignReadyPose();
        scene.add(gltf.scene);
        this.isReady.set(true);
      },
      undefined,
      () => {
        this.isReady.set(true);
      },
    );

    const renderLoop = (now: number): void => {
      if (this.lastFrameTimestamp > 0) {
        this.frameIntervals.push(now - this.lastFrameTimestamp);
        if (this.frameIntervals.length > 30) {
          this.frameIntervals.shift();
        }
        if (this.frameIntervals.length % 10 === 0) {
          const fps = computeAverageFps(this.frameIntervals);
          this.avatarFps.set(fps);
          this.fpsChanged.emit(fps);
        }
      }
      this.lastFrameTimestamp = now;

      this.smoothStepLeftArm();
      renderer.render(scene, camera);
      this.rafId = requestAnimationFrame(renderLoop);
    };

    this.rafId = requestAnimationFrame(renderLoop);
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

  private applyBlendshapes(blendshapes: readonly number[]): void {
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
          influences[targetIndex] = THREE.MathUtils.clamp(blendshapes[i] ?? 0, 0, 1);
        }
      }
    }
  }
}
