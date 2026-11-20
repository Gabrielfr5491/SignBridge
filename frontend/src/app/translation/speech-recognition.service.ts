import { inject, Injectable, NgZone, signal } from '@angular/core';
import {
  BrowserSpeechRecognition,
  BrowserSpeechRecognitionConstructor,
  BrowserSpeechRecognitionErrorEvent,
  BrowserSpeechRecognitionEvent,
  WindowWithSpeechRecognition,
} from './speech-recognition.types';
import { Via2SourceLanguage } from './text-to-sign.contracts';

@Injectable({ providedIn: 'root' })
export class SpeechRecognitionService {
  private readonly ngZone = inject(NgZone, { optional: true });

  private readonly supportedSignal = signal(this.resolveConstructor() !== null);
  private readonly listeningSignal = signal(false);
  private readonly transcriptSignal = signal('');
  private readonly errorSignal = signal<string | null>(null);

  private activeRecognition: BrowserSpeechRecognition | null = null;

  readonly isSupported = this.supportedSignal.asReadonly();
  readonly isListening = this.listeningSignal.asReadonly();
  readonly transcript = this.transcriptSignal.asReadonly();
  readonly errorMessage = this.errorSignal.asReadonly();

  refreshSupport(): boolean {
    const supported = this.resolveConstructor() !== null;
    this.supportedSignal.set(supported);
    return supported;
  }

  start(language: Via2SourceLanguage, onFinalTranscript?: (text: string) => void): void {
    const RecognitionCtor = this.resolveConstructor();
    if (!RecognitionCtor) {
      this.supportedSignal.set(false);
      this.listeningSignal.set(false);
      this.errorSignal.set('SpeechRecognition indisponível neste navegador.');
      return;
    }

    this.stop();
    this.supportedSignal.set(true);
    this.errorSignal.set(null);

    const recognition = new RecognitionCtor();
    recognition.lang = language;
    recognition.continuous = false;
    recognition.interimResults = true;
    recognition.maxAlternatives = 1;

    recognition.onresult = (event: BrowserSpeechRecognitionEvent) => {
      this.runInZone(() => {
        const parts: string[] = [];
        let hasFinal = false;

        for (let idx = 0; idx < event.results.length; idx++) {
          const result = event.results.item(idx);
          if (result.isFinal) {
            hasFinal = true;
          }
          const primary = result.item(0);
          if (primary?.transcript) {
            parts.push(primary.transcript.trim());
          }
        }

        const combined = parts.join(' ').trim();
        this.transcriptSignal.set(combined);

        if (hasFinal && combined.length > 0 && onFinalTranscript) {
          onFinalTranscript(combined);
        }
      });
    };

    recognition.onerror = (event: BrowserSpeechRecognitionErrorEvent) => {
      this.runInZone(() => {
        this.errorSignal.set(`Erro de reconhecimento de voz: ${event.error}`);
        this.listeningSignal.set(false);
        this.activeRecognition = null;
      });
    };

    recognition.onend = () => {
      this.runInZone(() => {
        this.listeningSignal.set(false);
        if (this.activeRecognition === recognition) {
          this.activeRecognition = null;
        }
      });
    };

    this.activeRecognition = recognition;
    this.listeningSignal.set(true);

    try {
      recognition.start();
    } catch (err: unknown) {
      this.listeningSignal.set(false);
      this.activeRecognition = null;
      this.errorSignal.set(
        `Não foi possível iniciar o microfone: ${err instanceof Error ? err.message : String(err)}`,
      );
    }
  }

  stop(): void {
    if (!this.activeRecognition) {
      this.listeningSignal.set(false);
      return;
    }

    const current = this.activeRecognition;
    this.activeRecognition = null;
    this.listeningSignal.set(false);
    try {
      current.stop();
    } catch {
      // Ignore stop error if recognition already terminated
    }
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
