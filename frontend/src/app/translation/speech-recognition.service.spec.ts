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
  onstart: (() => void) | null = null;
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
    expect(service.errorMessage()).toContain('não transforma fala em texto');
  });

  it('shows what it is hearing, hands it over at the end, and stops cleanly', () => {
    win.webkitSpeechRecognition = MockSpeechRecognition;
    const service = TestBed.inject(SpeechRecognitionService);
    expect(service.isSupported()).toBe(true);

    const ends: string[] = [];
    service.start('pt-BR', (heard) => ends.push(heard));

    const instance = MockSpeechRecognition.lastInstance;
    expect(instance).not.toBeNull();
    expect(instance?.started).toBe(true);
    expect(instance?.lang).toBe('pt-BR');
    expect(service.isListening()).toBe(true);

    instance?.emitTranscript('quero', false);
    expect(service.transcript()).toBe('quero');
    instance?.emitTranscript('quero água', true);
    expect(service.transcript()).toBe('quero água');
    expect(ends).toEqual([]);

    service.stop();
    expect(instance?.stopped).toBe(true);
    expect(service.isListening()).toBe(false);
    expect(ends).toEqual(['quero água']);
  });

  it('handles recognition errors by exposing error message and resetting listening state', () => {
    win.SpeechRecognition = MockSpeechRecognition;
    const service = TestBed.inject(SpeechRecognitionService);

    service.start('en-US');
    expect(service.isListening()).toBe(true);

    MockSpeechRecognition.lastInstance?.emitError('not-allowed');
    expect(service.isListening()).toBe(false);
    expect(service.errorMessage()).toContain('não autorizou o microfone');

    service.start('en-US');
    expect(service.errorMessage()).toBeNull();
    MockSpeechRecognition.lastInstance?.emitError('something-new');
    expect(service.errorMessage()).toContain('Tente de novo');

    // The page itself cancelled, so there is nothing to say.
    service.start('en-US');
    MockSpeechRecognition.lastInstance?.emitError('aborted');
    expect(service.errorMessage()).toBeNull();
  });

  it('hands over at the end the last thing that was heard, also when no browser result is final', () => {
    win.SpeechRecognition = MockSpeechRecognition;
    const service = TestBed.inject(SpeechRecognitionService);
    const ends: string[] = [];
    const listen = () => {
      service.start('pt-BR', (heard) => ends.push(heard));
      return MockSpeechRecognition.lastInstance!;
    };

    const first = listen();
    expect(service.isOpen()).toBe(false);
    first.onstart?.();
    expect(service.isOpen()).toBe(true);
    first.emitTranscript('bom', true);
    first.emitTranscript('bom dia', true);
    expect(ends).toEqual([]);
    first.onend?.();
    expect(ends).toEqual(['bom dia']);
    expect(service.isOpen()).toBe(false);

    const second = listen();
    expect(service.transcript()).toBe('');
    second.emitError('no-speech');
    second.onend?.();
    expect(ends).toEqual(['bom dia', '']);

    // Stopping still hands over the sentence, but aborting forgets it.
    const third = listen();
    third.emitTranscript('já volto', false);
    service.stop();
    expect(ends).toEqual(['bom dia', '', 'já volto']);
    const fourth = listen();
    fourth.emitTranscript('não era para', false);
    service.abort();
    fourth.onend?.();
    expect(fourth.stopped).toBe(true);
    expect(service.transcript()).toBe('');
    expect(service.isListening()).toBe(false);
    expect(ends).toHaveLength(3);
  });

  it('does not let a session that is over change the one that came after it', () => {
    win.SpeechRecognition = MockSpeechRecognition;
    const service = TestBed.inject(SpeechRecognitionService);
    service.start('pt-BR');
    const old = MockSpeechRecognition.lastInstance!;
    service.start('pt-BR');
    old.emitError('aborted');
    old.onend?.();
    expect(service.isListening()).toBe(true);
  });
});
