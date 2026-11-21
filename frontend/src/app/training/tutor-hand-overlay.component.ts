import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  input,
  viewChild,
} from '@angular/core';
import {
  HAND_CONNECTIONS,
  TUTOR_PALETTE,
  TutorEvaluateResponse,
  TutorJointFeedback,
} from './training.contracts';

const SEGMENT_FINGER_LOOKUP: readonly { finger: string; phalanx: number }[] = [
  // Thumb 0-1, 1-2, 2-3, 3-4
  { finger: 'Thumb', phalanx: 1 },
  { finger: 'Thumb', phalanx: 1 },
  { finger: 'Thumb', phalanx: 2 },
  { finger: 'Thumb', phalanx: 3 },
  // Index 0-5, 5-6, 6-7, 7-8
  { finger: 'Index', phalanx: 1 },
  { finger: 'Index', phalanx: 1 },
  { finger: 'Index', phalanx: 2 },
  { finger: 'Index', phalanx: 3 },
  // Middle 0-9, 9-10, 10-11, 11-12
  { finger: 'Middle', phalanx: 1 },
  { finger: 'Middle', phalanx: 1 },
  { finger: 'Middle', phalanx: 2 },
  { finger: 'Middle', phalanx: 3 },
  // Ring 0-13, 13-14, 14-15, 15-16
  { finger: 'Ring', phalanx: 1 },
  { finger: 'Ring', phalanx: 1 },
  { finger: 'Ring', phalanx: 2 },
  { finger: 'Ring', phalanx: 3 },
  // Pinky 0-17, 17-18, 18-19, 19-20
  { finger: 'Pinky', phalanx: 1 },
  { finger: 'Pinky', phalanx: 1 },
  { finger: 'Pinky', phalanx: 2 },
  { finger: 'Pinky', phalanx: 3 },
];

@Component({
  selector: 'sb-tutor-hand-overlay',
  standalone: true,
  templateUrl: './tutor-hand-overlay.component.html',
  styleUrl: './tutor-hand-overlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TutorHandOverlayComponent {
  private readonly canvasRef = viewChild<ElementRef<HTMLCanvasElement>>('overlayCanvas');

  readonly landmarks = input<readonly number[]>([]);
  readonly evaluation = input<TutorEvaluateResponse | null>(null);
  readonly latencyMs = input<number>(0);
  readonly isLeftHanded = input<boolean>(false);

  readonly overallBand = computed(() => this.evaluation()?.overallBand ?? 'Aguardando');
  readonly overallColor = computed(() => this.evaluation()?.overallColorHex ?? '#94A3B8');
  readonly maxErrorLabel = computed(() => {
    const ev = this.evaluation();
    return ev ? `${ev.maxErrorDegrees.toFixed(1)}°` : '—';
  });
  readonly redHints = computed(() => this.evaluation()?.redHints ?? []);

  constructor() {
    effect(() => {
      const lm = this.landmarks();
      const ev = this.evaluation();
      const leftHanded = this.isLeftHanded();
      this.drawOverlay(lm, ev, leftHanded);
    });
  }

  private drawOverlay(
    landmarks63: readonly number[],
    evaluation: TutorEvaluateResponse | null,
    isLeftHanded: boolean,
  ): void {
    const canvas = this.canvasRef()?.nativeElement;
    if (!canvas) {
      return;
    }

    const ctx = canvas.getContext('2d');
    if (!ctx) {
      return;
    }

    const width = canvas.width;
    const height = canvas.height;

    ctx.clearRect(0, 0, width, height);
    ctx.fillStyle = '#0f111a';
    ctx.fillRect(0, 0, width, height);

    if (landmarks63.length < 63) {
      ctx.fillStyle = '#94a3b8';
      ctx.font = '14px sans-serif';
      ctx.fillText('Aguardando captura ou postura de mão...', 24, height / 2);
      return;
    }

    const points = this.projectPoints(landmarks63, width, height);
    const defaultColor = evaluation?.overallColorHex ?? TUTOR_PALETTE.GREEN;

    ctx.lineCap = 'round';
    ctx.lineWidth = 5;

    for (let idx = 0; idx < HAND_CONNECTIONS.length; idx++) {
      const [aIdx, bIdx] = HAND_CONNECTIONS[idx];
      const a = points[aIdx];
      const b = points[bIdx];
      if (!a || !b) {
        continue;
      }

      const segmentJoint = this.resolveJointFeedback(idx, evaluation?.joints ?? []);
      ctx.strokeStyle = segmentJoint?.colorHex ?? defaultColor;
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.lineTo(b.x, b.y);
      ctx.stroke();
    }

    for (let j = 0; j < points.length; j++) {
      const pt = points[j];
      const color = this.resolveLandmarkColor(j, evaluation?.joints ?? [], defaultColor);
      ctx.fillStyle = color;
      ctx.beginPath();
      ctx.arc(pt.x, pt.y, j === 0 ? 7 : 5, 0, Math.PI * 2);
      ctx.fill();
    }

    ctx.fillStyle = '#f1f5f9';
    ctx.font = '12px sans-serif';
    ctx.fillText(
      isLeftHanded ? 'Mão Esquerda (Gabarito Espelhado)' : 'Mão Direita (Padrão)',
      14,
      20,
    );
  }

  private resolveJointFeedback(
    connectionIdx: number,
    joints: readonly TutorJointFeedback[],
  ): TutorJointFeedback | null {
    const spec = SEGMENT_FINGER_LOOKUP[connectionIdx];
    if (!spec) {
      return null;
    }

    for (const joint of joints) {
      if (joint.fingerName === spec.finger && joint.phalanxIndex === spec.phalanx) {
        return joint;
      }
    }
    return null;
  }

  private resolveLandmarkColor(
    landmarkIdx: number,
    joints: readonly TutorJointFeedback[],
    fallbackColor: string,
  ): string {
    if (landmarkIdx === 0) {
      return fallbackColor;
    }

    const fingerIdx = Math.floor((landmarkIdx - 1) / 4);
    const posInFinger = (landmarkIdx - 1) % 4;
    const fingerNames = ['Thumb', 'Index', 'Middle', 'Ring', 'Pinky'];
    const finger = fingerNames[fingerIdx];
    const phalanx = Math.min(3, Math.max(1, posInFinger));

    for (const joint of joints) {
      if (joint.fingerName === finger && joint.phalanxIndex === phalanx) {
        return joint.colorHex;
      }
    }

    return fallbackColor;
  }

  private projectPoints(
    landmarks63: readonly number[],
    width: number,
    height: number,
  ): { x: number; y: number }[] {
    let minX = Infinity;
    let maxX = -Infinity;
    let minY = Infinity;
    let maxY = -Infinity;

    for (let i = 0; i < 21; i++) {
      const x = landmarks63[i * 3] ?? 0;
      const y = landmarks63[i * 3 + 1] ?? 0;
      if (x < minX) minX = x;
      if (x > maxX) maxX = x;
      if (y < minY) minY = y;
      if (y > maxY) maxY = y;
    }

    const spanX = Math.max(0.05, maxX - minX);
    const spanY = Math.max(0.05, maxY - minY);
    const scale = Math.min((width - 80) / spanX, (height - 80) / spanY);
    const centerX = (minX + maxX) * 0.5;
    const centerY = (minY + maxY) * 0.5;

    const projected: { x: number; y: number }[] = [];
    for (let i = 0; i < 21; i++) {
      const x = landmarks63[i * 3] ?? 0;
      const y = landmarks63[i * 3 + 1] ?? 0;
      projected.push({
        x: width * 0.5 + (x - centerX) * scale,
        y: height * 0.52 + (y - centerY) * scale,
      });
    }

    return projected;
  }
}
