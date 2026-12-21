import { ChangeDetectionStrategy, Component, computed, input } from '@angular/core';
import { HAND_CONNECTIONS } from './training.contracts';

export function projectReference(landmarks: readonly number[]): { x: number; y: number }[] {
  if (landmarks.length < 63 || !landmarks.slice(0, 63).every(Number.isFinite)) return [];
  const points = Array.from({ length: 21 }, (_, i) => ({
    x: landmarks[3 * i],
    y: landmarks[3 * i + 1],
  }));
  const xs = points.map((p) => p.x),
    ys = points.map((p) => p.y);
  const minX = Math.min(...xs),
    maxX = Math.max(...xs),
    minY = Math.min(...ys),
    maxY = Math.max(...ys);
  const scale = Math.min(138 / Math.max(0.05, maxX - minX), 110 / Math.max(0.05, maxY - minY));
  return points.map((p) => ({
    x: 90 + (p.x - (minX + maxX) / 2) * scale,
    y: 70 + (p.y - (minY + maxY) / 2) * scale,
  }));
}

@Component({
  selector: 'sb-tutor-reference-diagram',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <svg
      viewBox="0 0 180 140"
      [attr.role]="decorative() ? null : 'img'"
      [attr.aria-hidden]="decorative() ? 'true' : null"
      [attr.aria-label]="decorative() ? null : label()"
      xmlns="http://www.w3.org/2000/svg"
    >
      @for (edge of edges(); track $index) {
        <line
          [attr.x1]="edge[0].x"
          [attr.y1]="edge[0].y"
          [attr.x2]="edge[1].x"
          [attr.y2]="edge[1].y"
        />
      }
      @for (point of points(); track $index) {
        <circle
          [attr.cx]="point.x"
          [attr.cy]="point.y"
          [attr.r]="$index === 0 ? 4.4 : 3.1"
          [class.wrist]="$index === 0"
        />
      }
    </svg>
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
      color: var(--green);
    }
    svg {
      display: block;
      width: 100%;
      height: auto;
    }
    line {
      stroke: currentColor;
      stroke-width: 2.6;
      stroke-linecap: round;
    }
    circle {
      fill: var(--paper);
      stroke: currentColor;
      stroke-width: 1.8;
    }
    .wrist {
      fill: currentColor;
    }
  `,
})
export class TutorReferenceDiagramComponent {
  readonly landmarks = input.required<readonly number[]>();
  readonly decorative = input(false);
  readonly label = input('Diagrama estático de referência da mão');
  readonly points = computed(() => projectReference(this.landmarks()));
  readonly edges = computed(() => {
    const points = this.points();
    return points.length === 21
      ? HAND_CONNECTIONS.map(([a, b]) => [points[a], points[b]] as const)
      : [];
  });
}
