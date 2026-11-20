import { TestBed } from '@angular/core/testing';
import { SpeechRecognitionService } from './speech-recognition.service';
import {
  BrowserSpeechRecognition,
  BrowserSpeechRecognitionErrorEvent,
  BrowserSpeechRecognitionEvent,
  BrowserSpeechRecognitionResult,
  WindowWithSpeechRecognition,
} from './speech-recognition.types';

class MockSpeechRecognition implements BrowserSpeechRecognition {
  static lastInstance: MockSpeechRecognition | null = null;

  lang = '';
  continuous = true;
  interimResults = false;
  maxAlternatives = 1;
  onresult: ((event: BrowserSpeechRecognitionEvent) => void) | null = null;
  onerror: ((event: BrowserSpeechRecognitionErrorEvent) => void) | null = null;
  onend: (() => void) | null = null;
  started = false;
  stopped = false;

  constructor() {
    MockSpeechRecognition.lastInstance = this;
  }

  start(): void {
    this.started = true;
  }

  stop(): void {
    this.stopped = true;
    this.onend?.();
  }

  abort(): void {
    this.stopped = true;
  }

  emitTranscript(transcript: string, isFinal: boolean): void {
    const result: BrowserSpeechRecognitionResult = {
      0: { transcript, confidence: 0.95 },
      length: 1,
      isFinal,
      item: () => ({ transcript, confidence: 0.95 }),
    };

    const event: BrowserSpeechRecognitionEvent = {
      resultIndex: 0,
      results: {
        0: result,
        length: 1,
        item: () => result,
      },
    };

    this.onresult?.(event);
  }

  emitError(errorCode: string): void {
    this.onerror?.({ error: errorCode });
  }
}

describe('SpeechRecognitionService', () => {
  const win = window as WindowWithSpeechRecognition;
  let originalStandard: WindowWithSpeechRecognition['SpeechRecognition'];
  let originalWebkit: WindowWithSpeechRecognition['webkitSpeechRecognition'];

  beforeEach(() => {
    originalStandard = win.SpeechRecognition;
    originalWebkit = win.webkitSpeechRecognition;
    delete win.SpeechRecognition;
    delete win.webkitSpeechRecognition;
    MockSpeechRecognition.lastInstance = null;
    TestBed.resetTestingModule();
  });

  afterEach(() => {
    if (originalStandard) {
      win.SpeechRecognition = originalStandard;
    } else {
      delete win.SpeechRecognition;
    }

    if (originalWebkit) {
      win.webkitSpeechRecognition = originalWebkit;
    } else {
      delete win.webkitSpeechRecognition;
    }
  });

  it('reports unsupported cleanly when browser lacks SpeechRecognition API', () => {
    const service = TestBed.inject(SpeechRecognitionService);
    expect(service.isSupported()).toBe(false);

    service.start('pt-BR');
    expect(service.isListening()).toBe(false);
    expect(service.errorMessage()).toContain('SpeechRecognition indisponível');
  });

  it('captures interim and final transcripts, invokes callback, and stops cleanly', () => {
    win.webkitSpeechRecognition = MockSpeechRecognition;
    const service = TestBed.inject(SpeechRecognitionService);
    expect(service.isSupported()).toBe(true);

    const finals: string[] = [];
    service.start('pt-BR', (text) => finals.push(text));

    const instance = MockSpeechRecognition.lastInstance;
    expect(instance).not.toBeNull();
    expect(instance?.started).toBe(true);
    expect(instance?.lang).toBe('pt-BR');
    expect(service.isListening()).toBe(true);

    instance?.emitTranscript('quero', false);
    expect(service.transcript()).toBe('quero');
    expect(finals).toEqual([]);

    instance?.emitTranscript('quero água', true);
    expect(service.transcript()).toBe('quero água');
    expect(finals).toEqual(['quero água']);

    service.stop();
    expect(instance?.stopped).toBe(true);
    expect(service.isListening()).toBe(false);
  });

  it('handles recognition errors by exposing error message and resetting listening state', () => {
    win.SpeechRecognition = MockSpeechRecognition;
    const service = TestBed.inject(SpeechRecognitionService);

    service.start('en-US');
    expect(service.isListening()).toBe(true);

    MockSpeechRecognition.lastInstance?.emitError('not-allowed');
    expect(service.isListening()).toBe(false);
    expect(service.errorMessage()).toContain('not-allowed');
  });
});
