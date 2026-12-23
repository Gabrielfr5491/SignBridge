import { inject, Injectable, NgZone, signal } from '@angular/core';
import {
  BrowserSpeechRecognition,
  BrowserSpeechRecognitionConstructor,
  BrowserSpeechRecognitionErrorEvent,
  BrowserSpeechRecognitionEvent,
  WindowWithSpeechRecognition,
} from './speech-recognition.types';
import { Via2SourceLanguage } from './text-to-sign.contracts';

/** After being told to stop, some browsers never say that they did. */
const LONGEST_STOP_MS = 3000;

function explain(error: string): string | null {
  switch (error) {
    case 'aborted':
      return null;
    case 'no-speech':
      return 'Nenhuma fala foi ouvida. Tente de novo ou escreva.';
    case 'not-allowed':
    case 'service-not-allowed':
      return 'O navegador não autorizou o microfone. Libere o microfone nas permissões do site ou escreva.';
    case 'audio-capture':
      return 'O microfone não foi encontrado ou está ocupado. Confira o aparelho ou escreva.';
    case 'network':
      return 'O navegador não conseguiu transformar a fala em texto. Confira a internet ou escreva.';
    default:
      return 'O navegador parou de ouvir. Tente de novo ou escreva.';
  }
}

@Injectable({ providedIn: 'root' })
export class SpeechRecognitionService {
  private readonly ngZone = inject(NgZone, { optional: true });

  private readonly supportedSignal = signal(this.resolveConstructor() !== null);
  private readonly listeningSignal = signal(false);
  private readonly openSignal = signal(false);
  private readonly transcriptSignal = signal('');
  private readonly errorSignal = signal<string | null>(null);

  private active: { recognition: BrowserSpeechRecognition; finish: () => void } | null = null;
  private stopTimeout: ReturnType<typeof setTimeout> | undefined;

  readonly isSupported = this.supportedSignal.asReadonly();
  /** From the request until the browser hands over what it heard. */
  readonly isListening = this.listeningSignal.asReadonly();
  /** The microphone is open, so what is said now is not lost. */
  readonly isOpen = this.openSignal.asReadonly();
  readonly transcript = this.transcriptSignal.asReadonly();
  readonly errorMessage = this.errorSignal.asReadonly();

  refreshSupport(): boolean {
    const supported = this.resolveConstructor() !== null;
    this.supportedSignal.set(supported);
    return supported;
  }

  /**
   * Listens to one sentence. Some browsers mark what they are still hearing as final and others never do,
   * so onEnd gets the last thing that was heard, once, when the browser stops listening.
   */
  start(language: Via2SourceLanguage, onEnd?: (heard: string, error: string | null) => void): void {
    this.abort();
    this.errorSignal.set(null);
    const RecognitionCtor = this.resolveConstructor();
    this.supportedSignal.set(RecognitionCtor !== null);
    if (!RecognitionCtor) {
      this.errorSignal.set(
        'Este navegador não transforma fala em texto. Use o Chrome, o Edge ou o Safari, ou escreva.',
      );
      onEnd?.('', 'unsupported');
      return;
    }

    const recognition = new RecognitionCtor();
    recognition.lang = language;
    recognition.continuous = false;
    recognition.interimResults = true;
    recognition.maxAlternatives = 1;

    let error: string | null = null;
    const finish = () => {
      const heard = this.transcriptSignal();
      this.release(recognition);
      onEnd?.(heard, error);
    };

    recognition.onstart = () => this.runInZone(() => this.openSignal.set(true));

    recognition.onresult = (event: BrowserSpeechRecognitionEvent) => {
      this.runInZone(() => {
        const heard = Array.from({ length: event.results.length }, (_, index) =>
          event.results.item(index).item(0)?.transcript.trim(),
        );
        this.transcriptSignal.set(heard.filter(Boolean).join(' '));
      });
    };

    recognition.onerror = (event: BrowserSpeechRecognitionErrorEvent) => {
      this.runInZone(() => {
        error = event.error;
        this.errorSignal.set(explain(error));
        finish();
      });
    };

    recognition.onend = () => this.runInZone(finish);

    this.active = { recognition, finish };
    this.listeningSignal.set(true);

    try {
      recognition.start();
    } catch {
      error = 'start';
      this.errorSignal.set(explain(error));
      finish();
    }
  }

  /** The browser still hands over what it heard until now. */
  stop(): void {
    const current = this.active;
    if (!current) return;
    this.stopTimeout ??= setTimeout(() => this.runInZone(current.finish), LONGEST_STOP_MS);
    try {
      current.recognition.stop();
    } catch {
      current.finish();
    }
  }

  /** Forgets what is being said. */
  abort(): void {
    const recognition = this.active?.recognition;
    if (!recognition) return;
    this.release(recognition);
    try {
      recognition.abort();
    } catch {
      // It was already over.
    }
  }

  private release(recognition: BrowserSpeechRecognition): void {
    recognition.onstart = recognition.onresult = recognition.onerror = recognition.onend = null;
    clearTimeout(this.stopTimeout);
    this.stopTimeout = undefined;
    this.active = null;
    this.transcriptSignal.set('');
    this.openSignal.set(false);
    this.listeningSignal.set(false);
  }

  private resolveConstructor(): BrowserSpeechRecognitionConstructor | null {
    if (typeof window === 'undefined') {
      return null;
    }

    const win = window as WindowWithSpeechRecognition;
    return win.SpeechRecognition ?? win.webkitSpeechRecognition ?? null;
  }

  private runInZone(fn: () => void): void {
    if (this.ngZone) {
      this.ngZone.run(fn);
    } else {
      fn();
    }
  }
}
