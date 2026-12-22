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
  { finger: 'Thumb', phalanx: 1 },
  { finger: 'Thumb', phalanx: 1 },
  { finger: 'Thumb', phalanx: 2 },
  { finger: 'Thumb', phalanx: 3 },
  { finger: 'Index', phalanx: 1 },
  { finger: 'Index', phalanx: 1 },
  { finger: 'Index', phalanx: 2 },
  { finger: 'Index', phalanx: 3 },
  { finger: 'Middle', phalanx: 1 },
  { finger: 'Middle', phalanx: 1 },
  { finger: 'Middle', phalanx: 2 },
  { finger: 'Middle', phalanx: 3 },
  { finger: 'Ring', phalanx: 1 },
  { finger: 'Ring', phalanx: 1 },
  { finger: 'Ring', phalanx: 2 },
  { finger: 'Ring', phalanx: 3 },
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

// Azul-marinho da marca: contraste alto com os traços claros nos dois temas.
const STAGE_COLOR = '#10234f';

@Component({
  selector: 'sb-tutor-hand-overlay',
  standalone: true,
  templateUrl: './tutor-hand-overlay.component.html',
  styleUrl: './tutor-hand-overlay.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class TutorHandOverlayComponent {
  private readonly referenceCanvasRef = viewChild<ElementRef<HTMLCanvasElement>>('referenceCanvas');
  private readonly canvasRef = viewChild<ElementRef<HTMLCanvasElement>>('overlayCanvas');

  readonly referenceLandmarks = input<readonly number[]>([]);
  readonly landmarks = input<readonly number[]>([]);
  readonly evaluation = input<TutorEvaluateResponse | null>(null);
  readonly latencyMs = input<number>(0);
  readonly isLeftHanded = input<boolean>(false);
  readonly handLost = input<boolean>(false);
  readonly demoOnly = input(false);
  readonly simulatedAttempt = input(false);
  readonly cameraHand = input<'esquerda' | 'direita' | null>(null);
  readonly attemptSource = computed(() =>
    this.demoOnly() || this.simulatedAttempt()
      ? 'Tentativa simulada'
      : this.cameraHand()
        ? 'Sua mão ao vivo · ' + this.cameraHand()
        : 'Sua tentativa',
  );

  readonly hasAttempt = computed(() => this.landmarks().length >= 63 && this.evaluation() !== null);

  readonly overallBand = computed(() => this.evaluation()?.overallBand ?? 'Ainda não avaliado');
  readonly overallColor = computed(() => this.evaluation()?.overallColorHex ?? '#CBD5E1');
  readonly maxErrorLabel = computed(() => {
    const ev = this.evaluation();
    return ev ? `${ev.maxErrorDegrees.toFixed(1)}°` : '—';
  });
  readonly redHints = computed(() => this.evaluation()?.redHints ?? []);

  readonly fingerAdjustments = computed<readonly FingerAdjustmentCallout[]>(() =>
    this.computeFingerAdjustments(this.evaluation()?.joints ?? []),
  );

  readonly primaryAdjustment = computed<FingerAdjustmentCallout | null>(() => {
    const all = this.fingerAdjustments();
    if (all.length > 0) {
      return all[0];
    }
    const ev = this.evaluation();
    if (ev?.primaryFingerToAdjust) {
      const label =
        ev.primaryFingerLabelPt ?? FINGER_LABELS_PT[ev.primaryFingerToAdjust] ?? 'Indicador';
      return {
        fingerKey: ev.primaryFingerToAdjust,
        fingerLabel: label,
        band: ev.overallBand === 'Red' ? 'Red' : 'Amber',
        maxErrorDegrees: ev.maxErrorDegrees,
        actionText:
          ev.primaryInstructionPt ??
          `Ajuste a posição do ${label.toLowerCase()} na direção da seta.`,
      };
    }
    return null;
  });

  readonly humanStatusLabel = computed(() => {
    if (this.handLost()) {
      return 'Reenquadre a mão na câmera';
    }
    const ev = this.evaluation();
    if (!ev || this.landmarks().length < 63) {
      return 'Ainda não avaliado';
    }
    if (ev.overallBand === 'Green') {
      return 'A posição da mão está próxima da referência';
    }
    return 'Ajuste sugerido na mão';
  });

  readonly primaryInstructionText = computed(() => {
    if (this.handLost()) {
      return 'Mantenha a mão visível à frente do tronco para continuar a avaliação.';
    }
    const ev = this.evaluation();
    if (!ev || this.landmarks().length < 63) {
      return this.demoOnly()
        ? 'Clique em "Ver exemplo de correção" para comparar uma tentativa simulada com a referência.'
        : 'Ative a câmera ou clique em "Ver exemplo de correção" acima para comparar com a referência.';
    }
    if (ev.overallBand === 'Green') {
      return 'Postura estática próxima da referência. O movimento, a expressão facial e o sinal completo não foram avaliados.';
    }
    const primary = this.primaryAdjustment();
    if (primary) {
      return (
        ev.primaryInstructionPt ??
        `Dedo ${primary.fingerLabel}: ajuste a posição do ${primary.fingerLabel.toLowerCase()} na direção da seta.`
      );
    }
    return 'Aproxime a mão do contorno tracejado da referência.';
  });

  constructor() {
    effect(() => {
      const refLm = this.referenceLandmarks();
      const leftHanded = this.isLeftHanded();
      this.drawReferenceCanvas(refLm, leftHanded);
    });

    effect(() => {
      const lm = this.landmarks();
      const refLm = this.referenceLandmarks();
      const ev = this.evaluation();
      const leftHanded = this.isLeftHanded();
      const lost = this.handLost();
      this.drawAttemptOverlay(lm, refLm, ev, leftHanded, lost);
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
          actionText: `Ajuste a posição do ${fingerLabel.toLowerCase()} na direção da seta.`,
        });
      }
    }
    return [...byFinger.values()].sort((a, b) => b.maxErrorDegrees - a.maxErrorDegrees);
  }

  private drawReferenceCanvas(ref63: readonly number[], isLeftHanded: boolean): void {
    const canvas = this.referenceCanvasRef()?.nativeElement;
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
    ctx.fillStyle = STAGE_COLOR;
    ctx.fillRect(0, 0, width, height);

    if (ref63.length < 63) {
      ctx.fillStyle = '#cbd5e1';
      ctx.font = '14px "Manrope Variable", Arial, sans-serif';
      ctx.fillText('Carregando postura de referência...', 24, height / 2);
      return;
    }

    const points = this.projectPoints(ref63, width, height);
    ctx.lineCap = 'round';
    ctx.strokeStyle = '#8eafd2';
    ctx.lineWidth = 5;

    for (const [aIdx, bIdx] of HAND_CONNECTIONS) {
      const a = points[aIdx];
      const b = points[bIdx];
      if (!a || !b) {
        continue;
      }
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.lineTo(b.x, b.y);
      ctx.stroke();
    }

    for (let j = 0; j < points.length; j++) {
      const pt = points[j];
      ctx.fillStyle = j === 0 ? '#f8fafc' : '#8eafd2';
      ctx.beginPath();
      ctx.arc(pt.x, pt.y, j === 0 ? 7 : 5, 0, Math.PI * 2);
      ctx.fill();
    }

    ctx.fillStyle = '#f8fafc';
    ctx.font = '600 13px "Manrope Variable", Arial, sans-serif';
    ctx.fillText(isLeftHanded ? 'Mão esquerda (espelhada)' : 'Mão direita (padrão)', 16, 24);
  }

  private drawAttemptOverlay(
    landmarks63: readonly number[],
    ref63: readonly number[],
    evaluation: TutorEvaluateResponse | null,
    isLeftHanded: boolean,
    handLost: boolean,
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
    ctx.fillStyle = STAGE_COLOR;
    ctx.fillRect(0, 0, width, height);

    if (handLost) {
      ctx.fillStyle = '#f8fafc';
      ctx.font = 'bold 15px "Manrope Variable", Arial, sans-serif';
      ctx.fillText('Mão fora do quadro — reenquadre sua mão', 24, height / 2);
      return;
    }

    if (landmarks63.length < 63) {
      ctx.fillStyle = '#cbd5e1';
      ctx.font = 'bold 14px "Manrope Variable", Arial, sans-serif';
      ctx.fillText('Ainda não avaliado — clique em "Ver exemplo de correção"', 20, height / 2);
      return;
    }

    const points = this.projectPoints(landmarks63, width, height);
    const refPoints = ref63.length >= 63 ? this.projectPoints(ref63, width, height) : null;

    // Draw reference ghost hand aligned over the student's hand
    if (refPoints) {
      ctx.save();
      ctx.strokeStyle = 'rgba(248, 250, 252, 0.42)';
      ctx.lineWidth = 3;
      ctx.setLineDash([6, 5]);
      for (const [aIdx, bIdx] of HAND_CONNECTIONS) {
        const ra = refPoints[aIdx];
        const rb = refPoints[bIdx];
        if (!ra || !rb) {
          continue;
        }
        ctx.beginPath();
        ctx.moveTo(ra.x, ra.y);
        ctx.lineTo(rb.x, rb.y);
        ctx.stroke();
      }
      ctx.restore();
    }

    const primary = this.primaryAdjustment();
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
      const isPrimaryFinger = primary !== null && segmentJoint?.fingerName === primary.fingerKey;

      if (isPrimaryFinger) {
        ctx.save();
        ctx.strokeStyle = '#f8fafc';
        ctx.lineWidth = 11;
        ctx.setLineDash([8, 5]);
        ctx.beginPath();
        ctx.moveTo(a.x, a.y);
        ctx.lineTo(b.x, b.y);
        ctx.stroke();
        ctx.restore();
      }

      ctx.strokeStyle = segmentJoint?.colorHex ?? defaultColor;
      ctx.lineWidth = isPrimaryFinger ? 6 : 5;
      ctx.beginPath();
      ctx.moveTo(a.x, a.y);
      ctx.lineTo(b.x, b.y);
      ctx.stroke();
    }

    for (let j = 0; j < points.length; j++) {
      const pt = points[j];
      const jointFeedback = this.resolveLandmarkJoint(j, joints);
      const color = jointFeedback?.colorHex ?? defaultColor;
      const isPrimary = primary !== null && jointFeedback?.fingerName === primary.fingerKey;

      if (isPrimary) {
        ctx.beginPath();
        ctx.arc(pt.x, pt.y, 10, 0, Math.PI * 2);
        ctx.fillStyle = '#0d1420';
        ctx.fill();
        ctx.lineWidth = 2.5;
        ctx.strokeStyle = '#f8fafc';
        ctx.stroke();
      }

      ctx.fillStyle = color;
      ctx.beginPath();
      ctx.arc(pt.x, pt.y, j === 0 ? 7 : isPrimary ? 6 : 5, 0, Math.PI * 2);
      ctx.fill();
    }

    // Draw directional arrow from primary displaced fingertip toward reference fingertip
    if (primary) {
      const tipIdx = FINGER_TIP_LANDMARK[primary.fingerKey];
      const tipPt = tipIdx !== undefined ? points[tipIdx] : undefined;
      const targetPt = tipIdx !== undefined && refPoints ? refPoints[tipIdx] : undefined;

      if (tipPt) {
        const endPt = targetPt ?? { x: tipPt.x, y: Math.max(40, tipPt.y - 44) };
        this.drawArrow(ctx, tipPt.x, tipPt.y, endPt.x, endPt.y);

        const labelText = `Ajustar ${primary.fingerLabel}`;
        ctx.font = 'bold 13px "Manrope Variable", Arial, sans-serif';
        const textWidth = ctx.measureText(labelText).width;
        const boxW = textWidth + 16;
        const boxH = 26;
        const boxX = Math.min(Math.max(12, tipPt.x - boxW * 0.5), width - boxW - 12);
        const boxY = Math.max(32, tipPt.y - 36);

        ctx.fillStyle = '#151f2e';
        ctx.fillRect(boxX, boxY, boxW, boxH);
        ctx.lineWidth = 2;
        ctx.strokeStyle = '#f8fafc';
        ctx.strokeRect(boxX, boxY, boxW, boxH);

        ctx.fillStyle = '#f8fafc';
        ctx.fillText(labelText, boxX + 8, boxY + 17);
      }
    }

    ctx.fillStyle = '#f8fafc';
    ctx.font = '600 13px "Manrope Variable", Arial, sans-serif';
    ctx.fillText(
      isLeftHanded ? 'Sua mão esquerda (com guia tracejada)' : 'Sua mão (com guia tracejada)',
      16,
      24,
    );
  }

  private drawArrow(
    ctx: CanvasRenderingContext2D,
    fromX: number,
    fromY: number,
    toX: number,
    toY: number,
  ): void {
    const dx = toX - fromX;
    const dy = toY - fromY;
    const dist = Math.hypot(dx, dy);
    if (dist < 4) {
      return;
    }

    const headLen = Math.min(15, Math.max(7, dist * 0.45));
    const angle = Math.atan2(dy, dx);

    ctx.save();
    ctx.strokeStyle = '#d9efff';
    ctx.fillStyle = '#d9efff';
    ctx.lineWidth = 5;
    ctx.beginPath();
    ctx.moveTo(fromX, fromY);
    ctx.lineTo(toX, toY);
    ctx.stroke();

    ctx.beginPath();
    ctx.moveTo(toX, toY);
    ctx.lineTo(
      toX - headLen * Math.cos(angle - Math.PI / 6),
      toY - headLen * Math.sin(angle - Math.PI / 6),
    );
    ctx.lineTo(
      toX - headLen * Math.cos(angle + Math.PI / 6),
      toY - headLen * Math.sin(angle + Math.PI / 6),
    );
    ctx.closePath();
    ctx.fill();
    ctx.restore();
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
    const scale = Math.min((width - 100) / spanX, (height - 96) / spanY);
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
