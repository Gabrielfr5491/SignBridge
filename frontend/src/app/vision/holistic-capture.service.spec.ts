import { TestBed } from '@angular/core/testing';
import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { HolisticCaptureService } from './holistic-capture.service';
import { VISION_WORKER_FACTORY } from './vision-worker.factory';

describe('HolisticCaptureService', () => {
  it('stops every owned track from a permission granted after cancellation', async () => {
    const saved = Object.getOwnPropertyDescriptor(navigator, 'mediaDevices');
    let resolveMedia!: (stream: MediaStream) => void;
    Object.defineProperty(navigator, 'mediaDevices', {
      configurable: true,
      value: {
        getUserMedia: () =>
          new Promise<MediaStream>((resolve) => {
            resolveMedia = resolve;
          }),
      },
    });
    try {
      const video = document.createElement('video');
      const fake = { postMessage: jest.fn(), terminate: jest.fn() };
      TestBed.configureTestingModule({
        providers: [{ provide: VISION_WORKER_FACTORY, useValue: () => fake }],
      });
      const session = TestBed.inject(HolisticCaptureService).createSession();
      const onFrame = jest.fn();
      const start = session.start({
        videoElement: video,
        sessionId: 'canceled',
        getSourceLanguage: () => 'LIBRAS-BR',
        getIsMirrored: () => false,
        onFrame,
      });
      session.stop(true);
      const stop1 = jest.fn();
      const stop2 = jest.fn();
      resolveMedia({
        getTracks: () => [{ stop: stop1 }, { stop: stop2 }],
      } as unknown as MediaStream);
      await expect(start).resolves.toBe(false);
      expect(stop1).toHaveBeenCalledTimes(1);
      expect(stop2).toHaveBeenCalledTimes(1);
      expect(video.srcObject).toBeUndefined();
      expect(session.isStreaming()).toBe(false);
      expect(onFrame).not.toHaveBeenCalled();
    } finally {
      if (saved) Object.defineProperty(navigator, 'mediaDevices', saved);
      else Reflect.deleteProperty(navigator, 'mediaDevices');
    }
  });
  it('initializes worker, forwards RESULT frames immediately without blocking on network, and cleans up on stop', async () => {
    const fakeWorker = {
      onmessage: null as ((ev: MessageEvent) => void) | null,
      onerror: null as ((ev: ErrorEvent) => void) | null,
      postMessage: jest.fn(),
      terminate: jest.fn(),
    };

    TestBed.configureTestingModule({
      providers: [
        { provide: VISION_WORKER_FACTORY, useValue: () => fakeWorker as unknown as Worker },
      ],
    });

    const service = TestBed.inject(HolisticCaptureService);
    const session = service.createSession();
    const receivedFrames: HolisticFramePayload[] = [];
    const fakeStream = { getTracks: () => [] } as unknown as MediaStream;

    const started = await session.start({
      existingStream: fakeStream,
      sessionId: 'test-sess',
      getSourceLanguage: () => 'LIBRAS-BR',
      getIsMirrored: () => true,
      onFrame: (payload) => receivedFrames.push(payload),
    });

    expect(started).toBe(true);
    expect(fakeWorker.postMessage).toHaveBeenCalledWith({ type: 'INIT' });

    fakeWorker.onmessage?.({
      data: { type: 'READY', delegate: 'CPU', initTimeMs: 12, warmUpMs: 0 },
    } as MessageEvent);
    expect(session.workerReady()).toBe(true);
    expect(session.workerStatus()).toBe('Pronto (CPU)');

    fakeWorker.onmessage?.({
      data: {
        type: 'RESULT',
        detectMs: 5,
        payload: {
          sessionId: 'test-sess',
          timestampMs: 123,
          sourceLanguage: 'LIBRAS-BR',
          isMirrored: true,
          poseWorldLandmarks: [],
          leftHandWorldLandmarks: [],
          rightHandWorldLandmarks: [],
          faceBlendshapes: [],
        },
      },
    } as MessageEvent);

    expect(receivedFrames).toHaveLength(1);
    session.stop(true);
    expect(fakeWorker.terminate).toHaveBeenCalled();
    expect(session.isStreaming()).toBe(false);
  });

  describe('with a device slower than the camera', () => {
    const closed: number[] = [];
    let now: number;
    let mode: 'live' | 'every' | 'paused';
    let read: number[];
    let session: ReturnType<HolisticCaptureService['createSession']>;
    let worker: { onmessage?: (event: { data: unknown }) => void };
    let busy: boolean;

    beforeEach(async () => {
      jest.useFakeTimers();
      now = 0;
      closed.length = 0;
      jest.spyOn(performance, 'now').mockImplementation(() => now);
      Object.assign(globalThis, {
        OffscreenCanvas: class {
          constructor(
            readonly width: number,
            readonly height: number,
          ) {}
          getContext = () => ({ drawImage: jest.fn() });
          transferToImageBitmap = () => {
            const at = now;
            return { close: () => closed.push(at) };
          };
        },
      });
      busy = false;
      const fake = {
        postMessage: (message: { type: string }) => (busy = message.type === 'FRAME'),
        terminate: jest.fn(),
      };
      worker = fake;
      TestBed.configureTestingModule({
        providers: [{ provide: VISION_WORKER_FACTORY, useValue: () => fake }],
      });
      read = [];
      session = TestBed.inject(HolisticCaptureService).createSession();
      await session.start({
        videoElement: {
          readyState: 4,
          videoWidth: 640,
          videoHeight: 480,
          play: async () => undefined,
        } as HTMLVideoElement,
        existingStream: { getTracks: () => [] } as unknown as MediaStream,
        sessionId: 'slow',
        getSourceLanguage: () => 'LIBRAS-BR',
        getIsMirrored: () => true,
        captureMode: () => mode,
        onFrame: (_, takenAt) => read.push(takenAt),
      });
      worker.onmessage?.({ data: { type: 'READY', delegate: 'CPU' } });
    });
    afterEach(() => {
      session.stop();
      Reflect.deleteProperty(globalThis, 'OffscreenCanvas');
      jest.restoreAllMocks();
      jest.useRealTimers();
    });
    /** Each image takes 200 ms to read. */
    function run(milliseconds: number) {
      for (const end = now + milliseconds; now < end;) {
        now += 40;
        jest.advanceTimersByTime(40);
        if (busy && now % 200 === 0) {
          busy = false;
          worker.onmessage?.({ data: { type: 'RESULT', payload: {} } });
        }
      }
    }

    it('reads the newest image in live mode', () => {
      mode = 'live';
      run(1000);
      expect(read.length).toBeLessThanOrEqual(5);
      expect(now - read.at(-1)!).toBeLessThanOrEqual(200);
      expect(session.delayMs()).toBe(0);
    });

    it('loses no image of a recording, reads them in order and says how late it is', () => {
      mode = 'every';
      run(1000);
      expect(session.delayMs()).toBeGreaterThan(400);
      run(2000);
      const steps = read.slice(1).map((at, i) => at - read[i]);
      expect(Math.max(...steps)).toBeLessThanOrEqual(80);
      expect(Math.min(...steps)).toBeGreaterThanOrEqual(60);
    });

    it('drops what is waiting when the recording ends, and reads nothing while paused', () => {
      mode = 'every';
      run(1000);
      mode = 'paused';
      run(400);
      const before = read.length;
      run(1000);
      expect(read.length).toBe(before);
      expect(session.delayMs()).toBe(0);
      expect(closed.length).toBeGreaterThan(5);
    });
  });
});
