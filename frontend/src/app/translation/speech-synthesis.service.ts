import { Injectable, signal } from '@angular/core';
import { Via1TargetSpokenLanguage } from './gloss-to-sentence.contracts';

/** Longer than any voice takes, because some browsers never say that they finished. */
const longestMs = (letters: number) => 5000 + letters * 120;

@Injectable({ providedIn: 'root' })
export class SpeechSynthesisService {
  private readonly supportedSignal = signal(this.detectSupport());
  private readonly enabledSignal = signal(false);
  private readonly speakingSignal = signal(false);
  private readonly lastSpokenTextSignal = signal('');
  private readonly lastSpokenLanguageSignal = signal<Via1TargetSpokenLanguage>('pt-BR');
  /** What is being said and what waits for it. */
  private readonly pending = new Set<SpeechSynthesisUtterance>();

  readonly isSupported = this.supportedSignal.asReadonly();
  readonly isEnabled = this.enabledSignal.asReadonly();
  readonly isSpeaking = this.speakingSignal.asReadonly();
  readonly lastSpokenText = this.lastSpokenTextSignal.asReadonly();
  readonly lastSpokenLanguage = this.lastSpokenLanguageSignal.asReadonly();

  refreshSupport(): boolean {
    const supported = this.detectSupport();
    this.supportedSignal.set(supported);
    return supported;
  }

  toggleEnabled(): void {
    const next = !this.enabledSignal();
    this.enabledSignal.set(next);
    if (!next) {
      this.cancel();
    }
  }

  setEnabled(enabled: boolean): void {
    this.enabledSignal.set(enabled);
    if (!enabled) {
      this.cancel();
    }
  }

  speak(text: string, language: Via1TargetSpokenLanguage): boolean {
    if (!this.enabledSignal()) {
      return false;
    }

    return this.speakNow(text, language);
  }

  /** Waits for what is being said, so that two messages in a row are both heard. */
  speakNext(text: string, language: Via1TargetSpokenLanguage): boolean {
    return this.enabledSignal() && this.speakNow(text, language, false);
  }

  speakNow(text: string, language: Via1TargetSpokenLanguage, interrupt = true): boolean {
    const trimmed = text.trim();
    if (!trimmed) {
      return false;
    }

    const supported = this.refreshSupport();
    if (!supported) {
      return false;
    }

    try {
      const synth = window.speechSynthesis;
      if (interrupt) {
        synth.cancel();
        this.pending.clear();
      }

      const utterance = new SpeechSynthesisUtterance(trimmed);
      utterance.lang = language;
      utterance.rate = 1.0;

      const done = () => {
        this.pending.delete(utterance);
        this.speakingSignal.set(this.pending.size > 0);
      };
      utterance.onend = utterance.onerror = done;
      this.pending.add(utterance);
      this.speakingSignal.set(true);
      const letters = [...this.pending].reduce((sum, { text }) => sum + text.length, 0);
      setTimeout(done, longestMs(letters));

      this.lastSpokenTextSignal.set(trimmed);
      this.lastSpokenLanguageSignal.set(language);
      synth.speak(utterance);
      return true;
    } catch {
      this.cancel();
      return false;
    }
  }

  cancel(): void {
    this.pending.clear();
    this.speakingSignal.set(false);
    if (typeof window !== 'undefined' && 'speechSynthesis' in window) {
      try {
        window.speechSynthesis.cancel();
      } catch {
        // Ignore teardown issues in headless/test environments.
      }
    }
  }

  private detectSupport(): boolean {
    return (
      typeof window !== 'undefined' &&
      'speechSynthesis' in window &&
      typeof window.speechSynthesis?.speak === 'function' &&
      typeof SpeechSynthesisUtterance === 'function'
    );
  }
}
