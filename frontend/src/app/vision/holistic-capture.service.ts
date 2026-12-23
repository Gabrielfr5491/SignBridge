import { inject, Injectable, NgZone, signal } from '@angular/core';
import {
  HandImageLandmarks,
  HolisticFramePayload,
  WorkerOutboundMessage,
} from '../contracts/holistic.contracts';
import { computeAverageFps } from '../telemetry/telemetry.utils';
import { VISION_WORKER_FACTORY, VisionWorkerFactory } from './vision-worker.factory';

export interface HolisticCaptureStartOptions {
  videoElement?: HTMLVideoElement | null;
  existingStream?: MediaStream | null;
  audio?: boolean;
  sessionId: string;
  getSourceLanguage: () => string;
  getIsMirrored: () => boolean;
  includeHandImageLandmarks?: () => boolean;
  /**
   * live (default) reads the newest image and skips the ones a slow device has no time for.
   * every keeps 15 images per second and reads them in order, even if the result comes later.
   * paused reads nothing while the camera stays open.
   */
  captureMode?: () => 'live' | 'every' | 'paused';
  onFrame: (
    payload: HolisticFramePayload,
    capturedAtMs: number,
    handImageLandmarks?: HandImageLandmarks,
  ) => void;
  onStatusChange?: (status: string) => void;
}

/** 15 images per second, the rate of the recognition model. */
const EVERY_INTERVAL_MS = 60;
/** Six seconds of delay. More images than this could fill the memory of a phone. */
const MAX_WAITING = 90;

export class HolisticCaptureSession {
  readonly isStreaming = signal(false);
  readonly workerReady = signal(false);
  readonly workerStatus = signal('Aguardando inicialização');
  readonly workerFps = signal(0);

  private worker: Worker | null = null;
  private workerBusy = false;
  private ownsMediaStream = false;
  private mediaStream: MediaStream | null = null;
  private captureCanvas: OffscreenCanvas | null = null;
  private captureCtx: OffscreenCanvasRenderingContext2D | null = null;
  private captureTimerId: number | null = null;
  private lastWorkerTickMs = 0;
  private lastDispatchedAtMs = 0;
  private lastKeptAtMs = 0;
  private readonly waiting: { bitmap: ImageBitmap; at: number }[] = [];
  private readonly workerIntervals: number[] = [];
  private activeOptions: HolisticCaptureStartOptions | null = null;

  constructor(
    private readonly createWorker: VisionWorkerFactory,
    private readonly ngZone: NgZone,
  ) {}

  async start(options: HolisticCaptureStartOptions): Promise<boolean> {
    if (this.isStreaming()) {
      return true;
    }

    this.activeOptions = options;
    this.initWorker(options);

    if (options.existingStream) {
      this.mediaStream = options.existingStream;
      this.ownsMediaStream = false;
      this.attachStreamToVideo(options.videoElement ?? null, this.mediaStream);
      this.isStreaming.set(true);
      this.scheduleCaptureLoop();
      return true;
    }

    if (typeof navigator === 'undefined' || !navigator.mediaDevices?.getUserMedia) {
      this.updateStatus('Este navegador não oferece suporte à captura de câmera.', options);
      this.stop(true);
      return false;
    }

    try {
      const stream = await navigator.mediaDevices.getUserMedia({
        video: {
          facingMode: 'user',
          width: { ideal: 640 },
          height: { ideal: 480 },
          frameRate: { ideal: 30 },
        },
        audio: options.audio ?? false,
      });
      if (this.activeOptions !== options) {
        for (const track of stream.getTracks()) track.stop();
        return false;
      }
      this.mediaStream = stream;
      this.ownsMediaStream = true;

      if (options.videoElement) {
        options.videoElement.srcObject = this.mediaStream;
        await options.videoElement.play().catch(() => undefined);
      }
      if (this.activeOptions !== options) return false;

      this.isStreaming.set(true);
      this.scheduleCaptureLoop();
      return true;
    } catch (err: unknown) {
      if (this.activeOptions !== options) return false;
      const reason = err instanceof Error ? err.name : '';
      const labels: Record<string, string> = {
        NotAllowedError:
          'O navegador bloqueou a câmera. Permita o acesso nas configurações e tente novamente.',
        NotFoundError: 'Nenhuma câmera foi encontrada. Conecte uma câmera e tente novamente.',
        NotReadableError:
          'A câmera não está disponível. Feche outro aplicativo que esteja usando a câmera e tente novamente.',
      };
      this.updateStatus(
        labels[reason] ?? 'Não foi possível acessar a câmera. Tente novamente.',
        options,
      );
      this.stop(true);
      return false;
    }
  }

  /** How long ago the image being read was taken. */
  delayMs(): number {
    return this.waiting.length ? performance.now() - this.waiting[0].at : 0;
  }

  private clearWaiting(): void {
    for (const { bitmap } of this.waiting.splice(0)) bitmap.close();
  }

  stop(stopOwnedMediaTracks = true): void {
    this.clearWaiting();
    if (this.captureTimerId !== null) {
      window.clearInterval(this.captureTimerId);
      this.captureTimerId = null;
    }

    if (stopOwnedMediaTracks && this.ownsMediaStream && this.mediaStream) {
      for (const track of this.mediaStream.getTracks()) {
        track.stop();
      }
    }

    if (this.ownsMediaStream && this.activeOptions?.videoElement) {
      this.activeOptions.videoElement.srcObject = null;
    }

    this.mediaStream = null;
    this.ownsMediaStream = false;
    this.worker?.terminate();
    this.worker = null;
    this.workerReady.set(false);
    this.workerBusy = false;
    this.isStreaming.set(false);
    this.workerFps.set(0);
    this.workerIntervals.length = 0;
    this.lastWorkerTickMs = 0;
    this.activeOptions = null;
  }

  private attachStreamToVideo(video: HTMLVideoElement | null, stream: MediaStream): void {
    if (!video) {
      return;
    }
    if (video.srcObject !== stream) {
      video.srcObject = stream;
    }
    void video.play().catch(() => undefined);
  }

  private initWorker(options: HolisticCaptureStartOptions): void {
    if (this.worker) {
      return;
    }

    const created = this.createWorker();
    if (!created) {
      this.updateStatus('Worker MediaPipe indisponível neste ambiente', options);
      return;
    }

    this.worker = created;
    this.updateStatus('Inicializando MediaPipe...', options);

    this.worker.onerror = (ev: ErrorEvent) => {
      this.ngZone.run(() => {
        if (this.worker !== created || this.activeOptions !== options) return;
        this.workerBusy = false;
        this.updateStatus(`Erro no Worker: ${ev.message || 'falha de carregamento'}`, options);
      });
    };

    this.worker.onmessage = (event: MessageEvent<WorkerOutboundMessage>) => {
      this.ngZone.run(() => {
        if (this.worker !== created || this.activeOptions !== options) return;
        const msg = event.data;
        if (msg.type === 'READY') {
          this.workerReady.set(true);
          this.updateStatus(`Pronto (${msg.delegate})`, options);
          return;
        }

        if (msg.type === 'INIT_ERROR') {
          this.workerBusy = false;
          this.updateStatus(`Erro na inicialização: ${msg.error}`, options);
          return;
        }

        if (msg.type === 'DETECT_ERROR') {
          this.workerBusy = false;
          return;
        }

        if (msg.type === 'RESULT') {
          // Immediately free the worker for the next 30 FPS frame without waiting on network RTT.
          this.workerBusy = false;
          this.recordWorkerFps();
          options.onFrame(msg.payload, this.lastDispatchedAtMs, msg.handImageLandmarks);
          if (this.waiting.length) this.captureAndDispatchFrame();
        }
      });
    };

    this.worker.postMessage({ type: 'INIT' });
  }

  private scheduleCaptureLoop(): void {
    if (this.captureTimerId !== null) {
      return;
    }

    this.captureTimerId = window.setInterval(() => {
      this.captureAndDispatchFrame();
    }, 33);
  }

  private captureAndDispatchFrame(): void {
    const options = this.activeOptions;
    if (!options || !this.worker || !this.workerReady()) {
      return;
    }

    const mode = options.captureMode?.() ?? 'live';
    if (mode !== 'every') this.clearWaiting();
    if (mode === 'paused' || (mode === 'live' && this.workerBusy)) return;
    const now = performance.now();
    if (mode === 'live') {
      const bitmap = this.takeImage(options);
      if (bitmap) this.dispatch(bitmap, now, options);
      return;
    }
    if (now - this.lastKeptAtMs >= EVERY_INTERVAL_MS && this.waiting.length < MAX_WAITING) {
      const bitmap = this.takeImage(options);
      if (bitmap) {
        this.lastKeptAtMs = now;
        this.waiting.push({ bitmap, at: now });
      }
    }
    const next = this.workerBusy ? undefined : this.waiting.shift();
    if (next) this.dispatch(next.bitmap, next.at, options);
  }

  private takeImage(options: HolisticCaptureStartOptions): ImageBitmap | null {
    const video = options.videoElement;
    if (!video || video.readyState < 2 || video.videoWidth === 0 || video.videoHeight === 0) {
      return null;
    }

    if (typeof OffscreenCanvas === 'undefined') {
      return null;
    }

    if (
      !this.captureCanvas ||
      this.captureCanvas.width !== video.videoWidth ||
      this.captureCanvas.height !== video.videoHeight
    ) {
      this.captureCanvas = new OffscreenCanvas(video.videoWidth, video.videoHeight);
      this.captureCtx = this.captureCanvas.getContext('2d');
    }

    if (!this.captureCtx || !this.captureCanvas) {
      return null;
    }

    this.captureCtx.drawImage(video, 0, 0, this.captureCanvas.width, this.captureCanvas.height);
    return this.captureCanvas.transferToImageBitmap();
  }

  private dispatch(bitmap: ImageBitmap, at: number, options: HolisticCaptureStartOptions): void {
    this.workerBusy = true;
    this.lastDispatchedAtMs = at;
    this.worker?.postMessage(
      {
        type: 'FRAME',
        bitmap,
        timestampMs: this.lastDispatchedAtMs,
        sessionId: options.sessionId,
        sourceLanguage: options.getSourceLanguage(),
        isMirrored: options.getIsMirrored(),
        includeHandImageLandmarks: options.includeHandImageLandmarks?.() ?? false,
      },
      [bitmap],
    );
  }

  private recordWorkerFps(): void {
    const now = performance.now();
    if (this.lastWorkerTickMs > 0) {
      this.workerIntervals.push(now - this.lastWorkerTickMs);
      if (this.workerIntervals.length > 30) {
        this.workerIntervals.shift();
      }
      this.workerFps.set(computeAverageFps(this.workerIntervals));
    }
    this.lastWorkerTickMs = now;
  }

  private updateStatus(status: string, options: HolisticCaptureStartOptions): void {
    this.workerStatus.set(status);
    options.onStatusChange?.(status);
  }
}

@Injectable({ providedIn: 'root' })
export class HolisticCaptureService {
  private readonly createWorker = inject(VISION_WORKER_FACTORY);
  private readonly ngZone = inject(NgZone);

  createSession(): HolisticCaptureSession {
    return new HolisticCaptureSession(this.createWorker, this.ngZone);
  }
}
