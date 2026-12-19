import { HandImageLandmarks } from '../contracts/holistic.contracts';
import { HAND_CONNECTIONS } from '../training/training.contracts';

export function clearHandOverlay(canvas: HTMLCanvasElement | undefined): void {
  canvas?.getContext('2d')?.clearRect(0, 0, canvas.width, canvas.height);
}

export function drawHandOverlay(
  canvas: HTMLCanvasElement,
  width: number,
  height: number,
  hands: HandImageLandmarks,
): void {
  if (width <= 0 || height <= 0) {
    clearHandOverlay(canvas);
    return;
  }
  // Match the video's intrinsic aspect ratio; CSS contain and mirroring align both layers.
  if (canvas.width !== width) canvas.width = width;
  if (canvas.height !== height) canvas.height = height;
  const ctx = canvas.getContext('2d');
  if (!ctx) return;
  ctx.clearRect(0, 0, width, height);
  ctx.lineCap = 'round';
  const size = Math.max(1, Math.min(width, height) / 180);
  const valid = (point: { x: number; y: number } | undefined) =>
    !!point && Number.isFinite(point.x) && Number.isFinite(point.y);

  for (const [points, color] of [
    [hands.left, '#b9f59e'],
    [hands.right, '#8cdbff'],
  ] as const) {
    if (!points.length) continue;
    ctx.beginPath();
    for (const [start, end] of HAND_CONNECTIONS) {
      const a = points[start];
      const b = points[end];
      if (!valid(a) || !valid(b)) continue;
      ctx.moveTo(a.x * width, a.y * height);
      ctx.lineTo(b.x * width, b.y * height);
    }
    ctx.strokeStyle = '#10233c';
    ctx.lineWidth = size * 2.15;
    ctx.stroke();
    ctx.strokeStyle = color;
    ctx.lineWidth = size;
    ctx.stroke();

    ctx.beginPath();
    for (const point of points) {
      if (!valid(point)) continue;
      const x = point.x * width;
      const y = point.y * height;
      ctx.moveTo(x + size, y);
      ctx.arc(x, y, size, 0, Math.PI * 2);
    }
    ctx.fillStyle = color;
    ctx.fill();
    ctx.strokeStyle = '#10233c';
    ctx.lineWidth = size * 0.4;
    ctx.stroke();
  }
}
