import { TestBed } from '@angular/core/testing';
import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { HolisticCaptureService } from './holistic-capture.service';
import { VISION_WORKER_FACTORY } from './vision-worker.factory';

describe('HolisticCaptureService', () => {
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
});
