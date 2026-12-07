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

const FINGER_LABELS_PT: Record<string, string> = {
  Thumb: 'Polegar',
  Index: 'Indicador',
  Middle: 'Médio',
  Ring: 'Anelar',
  Pinky: 'Mínimo',
};

const FINGER_TIP_LANDMARK: Record<string, number> = {
  Thumb: 4,
  Index: 8,
  Middle: 12,
  Ring: 16,
  Pinky: 20,
};

export interface FingerAdjustmentCallout {
  fingerKey: string;
  fingerLabel: string;
  band: 'Red' | 'Amber';
  maxErrorDegrees: number;
  actionText: string;
}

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
  readonly overallBandLabel = computed(() => {
    const band = this.evaluation()?.overallBand;
    if (band === 'Green') {
      return 'Alinhado';
    }
    if (band === 'Amber') {
      return 'Ajuste leve';
    }
    if (band === 'Red') {
      return 'Precisa de ajuste';
    }
    return 'Aguardando postura';
  });
  readonly overallColor = computed(() => this.evaluation()?.overallColorHex ?? '#94A3B8');
  readonly maxErrorLabel = computed(() => {
    const ev = this.evaluation();
    return ev ? `${ev.maxErrorDegrees.toFixed(1)}°` : '—';
  });
  readonly redHints = computed(() => this.evaluation()?.redHints ?? []);
  readonly fingerAdjustments = computed<readonly FingerAdjustmentCallout[]>(() =>
    this.computeFingerAdjustments(this.evaluation()?.joints ?? []),
  );

  constructor() {
    effect(() => {
      const lm = this.landmarks();
      const ev = this.evaluation();
      const leftHanded = this.isLeftHanded();
      this.drawOverlay(lm, ev, leftHanded);
    });
  }

  private computeFingerAdjustments(
    joints: readonly TutorJointFeedback[],
  ): FingerAdjustmentCallout[] {
    const byFinger = new Map<string, FingerAdjustmentCallout>();
    for (const joint of joints) {
      if (joint.band !== 'Red' && joint.band !== 'Amber') {
        continue;
      }
      const existing = byFinger.get(joint.fingerName);
      if (!existing || joint.angularErrorDegrees > existing.maxErrorDegrees) {
        const fingerLabel = FINGER_LABELS_PT[joint.fingerName] ?? joint.fingerName;
        byFinger.set(joint.fingerName, {
          fingerKey: joint.fingerName,
          fingerLabel,
          band: joint.band,
          maxErrorDegrees: joint.angularErrorDegrees,
          actionText:
            joint.band === 'Red'
              ? `Dedo ${fingerLabel}: ajustar posição (${joint.angularErrorDegrees.toFixed(0)}°)`
              : `Dedo ${fingerLabel}: ajuste fino (${joint.angularErrorDegrees.toFixed(0)}°)`,
        });
      }
    }
    return [...byFinger.values()].sort((a, b) => b.maxErrorDegrees - a.maxErrorDegrees);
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
    ctx.fillStyle = '#0b0f17';
    ctx.fillRect(0, 0, width, height);

    if (landmarks63.length < 63) {
      ctx.fillStyle = '#c0cce0';
      ctx.font = '15px sans-serif';
      ctx.fillText('Aguardando captura ou postura de mão...', 28, height / 2);
      return;
    }

    const points = this.projectPoints(landmarks63, width, height);
    const defaultColor = evaluation?.overallColorHex ?? TUTOR_PALETTE.GREEN;
    const joints = evaluation?.joints ?? [];

    ctx.lineCap = 'round';

    for (let idx = 0; idx < HAND_CONNECTIONS.length; idx++) {
      const [aIdx, bIdx] = HAND_CONNECTIONS[idx];
      const a = points[aIdx];
      const b = points[bIdx];
      if (!a || !b) {
        continue;
      }

      const segmentJoint = this.resolveJointFeedback(idx, joints);
      const needsHighlight = segmentJoint?.band === 'Red' || segmentJoint?.band === 'Amber';

      if (needsHighlight) {
        ctx.save();
        ctx.strokeStyle = '#f8fafc';
        ctx.lineWidth = segmentJoint.band === 'Red' ? 12 : 9;
        if (segmentJoint.band === 'Red') {
          ctx.setLineDash([8, 5]);
        }
        ctx.beginPath();
        ctx.moveTo(a.x, a.y);
        ctx.lineTo(b.x, b.y);
        ctx.stroke();
        ctx.restore();
      }

      ctx.strokeStyle = segmentJoint?.colorHex ?? defaultColor;
      ctx.lineWidth = needsHighlight ? 6 : 5;
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.lineTo(b.x, b.y);
      ctx.stroke();
    }

    for (let j = 0; j < points.length; j++) {
      const pt = points[j];
      const jointFeedback = this.resolveLandmarkJoint(j, joints);
      const color = jointFeedback?.colorHex ?? defaultColor;
      const needsHighlight = jointFeedback?.band === 'Red' || jointFeedback?.band === 'Amber';

      if (needsHighlight) {
        ctx.beginPath();
        ctx.arc(pt.x, pt.y, 10, 0, Math.PI * 2);
        ctx.fillStyle = '#0b0f17';
        ctx.fill();
        ctx.lineWidth = 2.5;
        ctx.strokeStyle = '#f8fafc';
        ctx.stroke();
      }

      ctx.fillStyle = color;
      ctx.beginPath();
      ctx.arc(pt.x, pt.y, j === 0 ? 8 : needsHighlight ? 6 : 5, 0, Math.PI * 2);
      ctx.fill();
    }

    const callouts = this.computeFingerAdjustments(joints);
    for (const callout of callouts) {
      const tipIdx = FINGER_TIP_LANDMARK[callout.fingerKey];
      const tipPt = tipIdx !== undefined ? points[tipIdx] : undefined;
      if (!tipPt) {
        continue;
      }

      const labelText = `${callout.fingerLabel}: ajustar (${callout.maxErrorDegrees.toFixed(0)}°)`;
      ctx.font = 'bold 13px sans-serif';
      const textWidth = ctx.measureText(labelText).width;
      const boxW = textWidth + 16;
      const boxH = 26;
      const boxX = Math.min(Math.max(12, tipPt.x - boxW * 0.5), width - boxW - 12);
      const boxY = Math.max(34, tipPt.y - 34);

      ctx.fillStyle = '#141c2b';
      ctx.fillRect(boxX, boxY, boxW, boxH);
      ctx.lineWidth = 2;
      ctx.strokeStyle = '#f8fafc';
      ctx.strokeRect(boxX, boxY, boxW, boxH);

      ctx.fillStyle = '#f8fafc';
      ctx.fillText(labelText, boxX + 8, boxY + 17);
    }

    ctx.fillStyle = '#f8fafc';
    ctx.font = '600 13px sans-serif';
    ctx.fillText(
      isLeftHanded ? 'Mão esquerda (referência espelhada)' : 'Mão direita (referência padrão)',
      16,
      24,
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

  private resolveLandmarkJoint(
    landmarkIdx: number,
    joints: readonly TutorJointFeedback[],
  ): TutorJointFeedback | null {
    if (landmarkIdx === 0) {
      return null;
    }

    const fingerIdx = Math.floor((landmarkIdx - 1) / 4);
    const posInFinger = (landmarkIdx - 1) % 4;
    const fingerNames = ['Thumb', 'Index', 'Middle', 'Ring', 'Pinky'];
    const finger = fingerNames[fingerIdx];
    const phalanx = Math.min(3, Math.max(1, posInFinger));

    for (const joint of joints) {
      if (joint.fingerName === finger && joint.phalanxIndex === phalanx) {
        return joint;
      }
    }

    return null;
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
    const scale = Math.min((width - 140) / spanX, (height - 110) / spanY);
    const centerX = (minX + maxX) * 0.5;
    const centerY = (minY + maxY) * 0.5;

    const projected: { x: number; y: number }[] = [];
    for (let i = 0; i < 21; i++) {
      const x = landmarks63[i * 3] ?? 0;
      const y = landmarks63[i * 3 + 1] ?? 0;
      projected.push({
        x: width * 0.5 + (x - centerX) * scale,
        y: height * 0.54 + (y - centerY) * scale,
      });
    }

    return projected;
  }
}
