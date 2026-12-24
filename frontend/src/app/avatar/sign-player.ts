import * as THREE from 'three';
import { ARKIT_52_BLENDSHAPES, ARKIT_INDEX_BY_NAME } from '../contracts/arkit-blendshapes';

/** Suba este número sempre que models/avatar-signs mudar: os clipes ficam um ano no cache do navegador. */
const SIGN_LIBRARY_VERSION = 3;

const RAISE_SECONDS = 0.4;
const LOWER_SECONDS = 0.5;
const UNMARKED_TAIL_SECONDS = 0.22;

/** Clipe de um sinal e o trecho dele em que o sinal acontece, sem a subida e a descida das mãos. */
export interface SignClip {
  readonly clip: THREE.AnimationClip;
  readonly start: number;
  readonly end: number;
  readonly faceFps: number;
  readonly face: readonly { readonly index: number; readonly weights: readonly number[] }[];
}

interface ClipExtras {
  signStart?: number;
  signEnd?: number;
  faceFps?: number;
  face?: Record<string, number[]>;
}

interface LoadedGltf {
  animations: THREE.AnimationClip[];
  parser: { json: { animations?: { extras?: ClipExtras }[] } };
}

export function versionedClipUrl(url: string): string {
  if (!url.includes('/api/clips/')) {
    return url;
  }
  return `${url}${url.includes('?') ? '&' : '?'}v=${SIGN_LIBRARY_VERSION}`;
}

export function readSignClip(gltf: LoadedGltf): SignClip {
  const clip = gltf.animations[0];
  if (!clip) {
    throw new Error('O arquivo não contém animação.');
  }

  // O GLTFLoader não repassa os extras da animação para o AnimationClip.
  const extras = gltf.parser.json.animations?.[0]?.extras ?? {};
  return {
    clip,
    start: extras.signStart ?? 0,
    end: extras.signEnd ?? clip.duration - Math.min(UNMARKED_TAIL_SECONDS, clip.duration * 0.45),
    faceFps: extras.faceFps ?? 1,
    face: Object.entries(extras.face ?? {}).flatMap(([name, weights]) => {
      const index = ARKIT_INDEX_BY_NAME.get(name);
      return index === undefined ? [] : [{ index, weights }];
    }),
  };
}

/**
 * Encadeia sinais como numa frase: as mãos sobem no primeiro, passam direto de um sinal ao seguinte e só descem
 * depois do último.
 */
export class SignPlayer {
  private readonly mixer: THREE.AnimationMixer;
  private readonly fading: THREE.AnimationAction[] = [];
  private readonly face = new Array<number>(ARKIT_52_BLENDSHAPES.length).fill(0);
  private sentenceFace: readonly number[] = [];
  private sign: SignClip | null = null;
  private action: THREE.AnimationAction | null = null;

  constructor(root: THREE.Object3D) {
    this.mixer = new THREE.AnimationMixer(root);
  }

  set speed(value: number) {
    this.mixer.timeScale = value;
  }

  /** O sinal atual já foi mostrado por inteiro; o próximo pode entrar. */
  get isSignDone(): boolean {
    return !!this.sign && !!this.action && this.action.time >= this.sign.end;
  }

  /** Nenhum sinal está mexendo o avatar. */
  get isResting(): boolean {
    return !this.action && this.fading.length === 0;
  }

  play(sign: SignClip, crossFadeSeconds: number): void {
    const previous = this.action;
    const blend = previous
      ? Math.min(crossFadeSeconds, (sign.end - sign.start) * 0.8)
      : RAISE_SECONDS;

    // Cópia própria: a mesma palavra pode aparecer duas vezes seguidas na frase.
    const action = this.mixer.clipAction(sign.clip.clone());
    action.setLoop(THREE.LoopOnce, 1);
    action.clampWhenFinished = true;
    action.time = Math.max(0, sign.start - (previous ? blend / 2 : blend));
    action.play();
    action.fadeIn(blend);
    if (previous) {
      previous.fadeOut(blend);
      this.fading.push(previous);
    }

    this.sign = sign;
    this.action = action;
  }

  /** Desce as mãos até a pose em que o avatar estava antes do primeiro sinal. */
  release(): void {
    if (!this.action) {
      return;
    }
    this.action.fadeOut(LOWER_SECONDS);
    this.fading.push(this.action);
    this.action = null;
    this.sign = null;
  }

  stop(): void {
    this.mixer.stopAllAction();
    for (const action of [...this.fading, this.action]) {
      if (action) {
        this.discard(action);
      }
    }
    this.fading.length = 0;
    this.action = null;
    this.sign = null;
    this.face.fill(0);
  }

  update(deltaSeconds: number): void {
    this.mixer.update(deltaSeconds);
    for (let i = this.fading.length - 1; i >= 0; i--) {
      if (this.fading[i].getEffectiveWeight() === 0) {
        this.discard(this.fading[i]);
        this.fading.splice(i, 1);
      }
    }
    this.updateFace(deltaSeconds);
  }

  /** Expressão que vale para a frase toda, como a de pergunta ou de negação. */
  setSentenceFace(weights: readonly number[]): void {
    this.sentenceFace = weights;
  }

  /** Expressão do sinal somada à da frase: em cada músculo vale a mais forte. */
  get faceWeights(): readonly number[] {
    return this.face;
  }

  private updateFace(deltaSeconds: number): void {
    const signFace = new Map<number, number>();
    if (this.sign && this.action) {
      const frame = this.action.time * this.sign.faceFps;
      for (const { index, weights } of this.sign.face) {
        const at = Math.min(weights.length - 1, Math.floor(frame));
        const next = Math.min(weights.length - 1, at + 1);
        signFace.set(
          index,
          THREE.MathUtils.lerp(weights[at], weights[next], Math.min(1, frame - at)),
        );
      }
    }

    const ease = 1 - Math.exp(-deltaSeconds * this.mixer.timeScale * 16);
    for (let i = 0; i < this.face.length; i++) {
      const target = Math.max(signFace.get(i) ?? 0, this.sentenceFace[i] ?? 0);
      this.face[i] += (target - this.face[i]) * ease;
    }
  }

  private discard(action: THREE.AnimationAction): void {
    const clip = action.getClip();
    action.stop();
    this.mixer.uncacheAction(clip);
    this.mixer.uncacheClip(clip);
  }
}
