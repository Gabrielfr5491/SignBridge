import { TestBed } from '@angular/core/testing';
import { SpeechSynthesisService } from './speech-synthesis.service';

describe('SpeechSynthesisService', () => {
  const originalSpeechSynthesis = Object.getOwnPropertyDescriptor(window, 'speechSynthesis');
  const originalUtterance = Object.getOwnPropertyDescriptor(globalThis, 'SpeechSynthesisUtterance');

  afterEach(() => {
    if (originalSpeechSynthesis) {
      Object.defineProperty(window, 'speechSynthesis', originalSpeechSynthesis);
    } else {
      Reflect.deleteProperty(window, 'speechSynthesis');
    }

    if (originalUtterance) {
      Object.defineProperty(globalThis, 'SpeechSynthesisUtterance', originalUtterance);
    } else {
      Reflect.deleteProperty(globalThis, 'SpeechSynthesisUtterance');
    }
  });

  it('degrades gracefully when speechSynthesis API is unavailable in headless jsdom', () => {
    Reflect.deleteProperty(window, 'speechSynthesis');

    TestBed.configureTestingModule({});
    const service = TestBed.inject(SpeechSynthesisService);

    expect(service.refreshSupport()).toBe(false);
    expect(service.speak('Eu te ajudo.', 'pt-BR')).toBe(false);
    expect(service.isSpeaking()).toBe(false);
  });

  it('speaks refined sentence with target language when browser TTS is available and enabled', () => {
    const cancelSpy = jest.fn();
    const speakSpy = jest.fn((utterance: { onstart?: () => void; onend?: () => void }) => {
      utterance.onstart?.();
      utterance.onend?.();
    });

    class MockUtterance {
      lang = '';
      rate = 1;
      onstart?: () => void;
      onend?: () => void;
      onerror?: () => void;

      constructor(public readonly text: string) {}
    }

    Object.defineProperty(window, 'speechSynthesis', {
      configurable: true,
      value: { cancel: cancelSpy, speak: speakSpy },
    });
    Object.defineProperty(globalThis, 'SpeechSynthesisUtterance', {
      configurable: true,
      value: MockUtterance,
    });

    TestBed.configureTestingModule({});
    const service = TestBed.inject(SpeechSynthesisService);

    expect(service.refreshSupport()).toBe(true);
    expect(service.isEnabled()).toBe(false);
    expect(service.speak('I help you.', 'en-US')).toBe(false);
    expect(speakSpy).not.toHaveBeenCalled();

    expect(service.speakNow('I help you.', 'en-US')).toBe(true);
    expect(cancelSpy).toHaveBeenCalledTimes(1);
    expect(speakSpy).toHaveBeenCalledTimes(1);
    expect(service.lastSpokenText()).toBe('I help you.');
    expect(service.lastSpokenLanguage()).toBe('en-US');

    service.toggleEnabled();
    expect(service.isEnabled()).toBe(true);
    expect(service.speak('Eu te ajudo.', 'pt-BR')).toBe(true);
    expect(cancelSpy).toHaveBeenCalledTimes(2);
    expect(speakSpy).toHaveBeenCalledTimes(2);

    expect(service.speakNext('Quero pagar.', 'pt-BR')).toBe(true);
    expect(cancelSpy).toHaveBeenCalledTimes(2);
    expect(speakSpy).toHaveBeenCalledTimes(3);
    service.setEnabled(false);
    expect(service.speakNext('Obrigado.', 'pt-BR')).toBe(false);
  });

  it('is speaking until the last of the texts that wait was said, or the browser forgot to say so', () => {
    jest.useFakeTimers();
    const spoken: { text: string; onend?: () => void; onerror?: () => void }[] = [];
    Object.defineProperty(window, 'speechSynthesis', {
      configurable: true,
      value: { cancel: jest.fn(), speak: (utterance: { text: string }) => spoken.push(utterance) },
    });
    Object.defineProperty(globalThis, 'SpeechSynthesisUtterance', {
      configurable: true,
      value: class {
        constructor(readonly text: string) {}
      },
    });
    try {
      const service = TestBed.inject(SpeechSynthesisService);
      service.setEnabled(true);
      service.speakNext('Boa tarde.', 'pt-BR');
      service.speakNext('Quero pagar.', 'pt-BR');
      expect(service.isSpeaking()).toBe(true);
      spoken[0].onend?.();
      expect(service.isSpeaking()).toBe(true);
      spoken[1].onend?.();
      expect(service.isSpeaking()).toBe(false);

      // What was cancelled says so late, when something else is already being said.
      service.speakNow('Boleto.', 'pt-BR');
      service.speakNow('Cartão.', 'pt-BR');
      spoken[2].onerror?.();
      expect(service.isSpeaking()).toBe(true);
      jest.advanceTimersByTime(4000);
      expect(service.isSpeaking()).toBe(true);
      jest.advanceTimersByTime(4000);
      expect(service.isSpeaking()).toBe(false);
    } finally {
      jest.useRealTimers();
    }
  });
});
