import {
  ChangeDetectionStrategy,
  Component,
  effect,
  ElementRef,
  input,
  OnDestroy,
  viewChild,
} from '@angular/core';
import { ARKIT_INDEX_BY_NAME } from '../contracts/arkit-blendshapes';
import { MotionFrame } from './motion';

type Point = readonly [x: number, y: number];
const FINGERS = [0, 4, 8, 12, 16].map((tip) => [0, tip + 1, tip + 2, tip + 3, tip + 4]);
const METERS_TALL = 1.1;
const HEAD_RADIUS = 0.105;

/** Draws what a recording keeps: body, hands and expression as lines, never the image of the person. */
@Component({
  selector: 'sb-motion-figure',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `<canvas
    #canvas
    width="300"
    height="340"
    role="img"
    [attr.aria-label]="label()"
  ></canvas>`,
  styles: `
    :host {
      display: block;
    }
    canvas {
      display: block;
      width: 100%;
      height: auto;
      background: #10234f;
      border-radius: inherit;
    }
  `,
})
export class MotionFigureComponent implements OnDestroy {
  readonly label = input('Desenho dos movimentos que ficam guardados');
  /** One frame from the camera, or a whole take that plays in a loop. */
  readonly frame = input<MotionFrame | null>(null);
  readonly take = input<readonly MotionFrame[] | null>(null);
  readonly mirrored = input(false);
  private readonly canvas = viewChild.required<ElementRef<HTMLCanvasElement>>('canvas');
  private animation = 0;

  constructor() {
    effect(() => {
      cancelAnimationFrame(this.animation);
      const take = this.take();
      if (take?.length) this.play(take);
      else this.draw(this.frame());
    });
  }

  ngOnDestroy() {
    cancelAnimationFrame(this.animation);
  }

  private play(take: readonly MotionFrame[]) {
    const started = performance.now();
    const length = take[take.length - 1].time - take[0].time + 600;
    const next = () => {
      const time = take[0].time + ((performance.now() - started) % length);
      const upcoming = take.findIndex((frame) => frame.time > time);
      this.draw(take.at(upcoming < 0 ? -1 : Math.max(0, upcoming - 1)) ?? take[0]);
      this.animation = requestAnimationFrame(next);
    };
    next();
  }

  private draw(frame: MotionFrame | null) {
    const canvas = this.canvas().nativeElement;
    const context = canvas.getContext('2d');
    if (!context) return;
    const { width, height } = canvas;
    context.clearRect(0, 0, width, height);
    if (!frame) return;
    const scale = height / METERS_TALL;
    const middle: Point = [
      (frame.pose[33] + frame.pose[36]) / 2,
      (frame.pose[34] + frame.pose[37]) / 2,
    ];
    const place = (x: number, y: number): Point => [
      width / 2 + (x - middle[0]) * scale * (this.mirrored() ? -1 : 1),
      height * 0.45 + (y - middle[1]) * scale,
    ];
    const body = (index: number) => place(frame.pose[index * 3], frame.pose[index * 3 + 1]);
    const between = (a: Point, b: Point): Point => [(a[0] + b[0]) / 2, (a[1] + b[1]) / 2];
    const line = (points: Point[], color: string, thickness: number) => {
      context.strokeStyle = color;
      context.lineWidth = thickness;
      context.beginPath();
      points.forEach(([x, y], i) => (i ? context.lineTo(x, y) : context.moveTo(x, y)));
      context.stroke();
    };
    context.lineCap = context.lineJoin = 'round';

    const [shoulderA, shoulderB, hipA, hipB] = [body(11), body(12), body(23), body(24)];
    line([shoulderA, shoulderB, hipB, hipA, shoulderA], '#5c86d6', 5);
    line([shoulderA, body(13), body(15)], '#80d5fb', 7);
    line([shoulderB, body(14), body(16)], '#80d5fb', 7);
    this.drawHead(context, frame, between(body(7), body(8)), body, line, scale);
    for (const [points, wrist] of [
      [frame.left, 15],
      [frame.right, 16],
    ] as const) {
      if (!points.length) continue;
      // The tracker places each hand around its own centre, so it is moved to the wrist of the body.
      const joint = (index: number) =>
        place(
          points[index * 3] - points[0] + frame.pose[wrist * 3],
          points[index * 3 + 1] - points[1] + frame.pose[wrist * 3 + 1],
        );
      for (const finger of FINGERS) line(finger.map(joint), '#b9f59e', 3.5);
    }
  }

  private drawHead(
    context: CanvasRenderingContext2D,
    frame: MotionFrame,
    center: Point,
    body: (index: number) => Point,
    line: (points: Point[], color: string, thickness: number) => void,
    scale: number,
  ) {
    const radius = HEAD_RADIUS * scale;
    context.fillStyle = '#10234f';
    context.strokeStyle = '#80d5fb';
    context.lineWidth = 5;
    context.beginPath();
    context.arc(center[0], center[1], radius, 0, Math.PI * 2);
    context.fill();
    context.stroke();
    const value = (name: string) => frame.face[ARKIT_INDEX_BY_NAME.get(name) ?? -1] ?? 0;
    const brow = radius * (0.26 + value('browInnerUp') * 0.3 - value('browDownLeft') * 0.16);
    // The nose tells where the head points to; the rest of the face is a fixed drawing.
    const turn = Math.max(-0.35, Math.min(0.35, (body(0)[0] - center[0]) / radius / 2)) * radius;
    for (const side of [-0.38, 0.38]) {
      const [x, y] = [center[0] + turn + side * radius, center[1] - radius * 0.1];
      line(
        [
          [x, y - 0.5],
          [x, y + 0.5],
        ],
        'white',
        6,
      );
      line(
        [
          [x - radius * 0.2, y - brow],
          [x + radius * 0.2, y - brow],
        ],
        'white',
        3,
      );
    }
    const mouth: Point = [center[0] + turn, center[1] + radius * 0.45];
    const half = radius * (0.24 + value('mouthSmileLeft') * 0.16);
    const curve = radius * (value('mouthSmileLeft') - value('mouthFrownLeft')) * 0.3;
    const open = radius * value('jawOpen') * 0.8;
    context.strokeStyle = 'white';
    context.lineWidth = 3;
    context.beginPath();
    context.moveTo(mouth[0] - half, mouth[1] - curve / 2);
    context.quadraticCurveTo(
      mouth[0],
      mouth[1] + curve - open / 2,
      mouth[0] + half,
      mouth[1] - curve / 2,
    );
    context.quadraticCurveTo(
      mouth[0],
      mouth[1] + curve + open,
      mouth[0] - half,
      mouth[1] - curve / 2,
    );
    context.stroke();
  }
}
