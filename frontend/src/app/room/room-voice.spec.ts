import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { RoomVoice } from './room-voice';

describe('RoomVoice', () => {
  function setup() {
    const isListening = signal(false);
    const isOpen = signal(false);
    const isSpeaking = signal(false);
    const isEnabled = signal(true);
    const transcript = signal('');
    const errorMessage = signal<string | null>(null);
    const sent: string[] = [];
    const spoken: string[] = [];
    let starts = 0;
    let ended: ((heard: string, error: string | null) => void) | undefined;
    const settle = () => TestBed.flushEffects();
    /** The browser stops listening. */
    const end = (error: string | null = null, message: string | null = null) => {
      const heard = transcript();
      isListening.set(false);
      isOpen.set(false);
      transcript.set('');
      errorMessage.set(message);
      ended?.(heard, error);
      settle();
    };
    const recognition = {
      isListening,
      isOpen,
      transcript,
      errorMessage,
      start: (_: string, onEnd?: typeof ended) => {
        starts++;
        ended = onEnd;
        errorMessage.set(null);
        isListening.set(true);
      },
      stop: jest.fn(),
      abort: jest.fn(() => {
        ended = undefined;
        isListening.set(false);
        transcript.set('');
      }),
    };
    const synthesis = {
      isEnabled,
      isSpeaking,
      speakNext: (text: string) => {
        spoken.push(text);
        isSpeaking.set(true);
        return true;
      },
      cancel: jest.fn(() => isSpeaking.set(false)),
    };
    const voice = TestBed.runInInjectionContext(
      () =>
        new RoomVoice(
          recognition,
          synthesis,
          () => 'pt-BR',
          (sentence) => sent.push(sentence),
        ),
    );
    return {
      voice,
      sent,
      spoken,
      recognition,
      isEnabled,
      starts: () => starts,
      toggle: () => {
        voice.toggle();
        settle();
      },
      open: () => {
        isOpen.set(true);
        settle();
      },
      hear: (text: string) => {
        transcript.set(text);
        settle();
      },
      end,
      read: (text: string) => {
        voice.read(text, 'pt-BR');
        settle();
      },
      finishReading: () => {
        isSpeaking.set(false);
        settle();
      },
      settle,
    };
  }

  it('makes a message of each sentence until nobody speaks', () => {
    const { voice, sent, starts, toggle, open, hear, end } = setup();
    toggle();
    expect(voice.isOn()).toBe(true);
    expect(voice.status()).toBe('Abrindo o microfone…');
    open();
    expect(voice.status()).toContain('Pode falar');
    hear('bom dia');
    expect(voice.hearing()).toBe('bom dia');
    end();
    expect(sent).toEqual(['Bom dia']);
    expect(voice.hearing()).toBe('');
    expect(starts()).toBe(2);
    // The microphone opens again at once, which is nothing to tell.
    expect(voice.status()).toContain('Pode falar');

    hear('em que posso ajudar');
    end();
    end('no-speech', 'Nenhuma fala foi ouvida.');
    expect(sent).toEqual(['Bom dia', 'Em que posso ajudar']);
    expect(starts()).toBe(3);
    expect(voice.isOn()).toBe(false);
    expect(voice.status()).toContain('desligou');
    expect(voice.problem()).toBe('');
  });

  it('turns off at a touch, but still sends what was said', () => {
    const { voice, sent, recognition, starts, toggle, hear, end } = setup();
    toggle();
    hear('até logo');
    toggle();
    expect(recognition.stop).toHaveBeenCalled();
    expect(voice.isOn()).toBe(false);
    end();
    expect(sent).toEqual(['Até logo']);
    expect(starts()).toBe(1);
    expect(voice.status()).toBe('');

    // A second touch before the browser is done is a new turn.
    toggle();
    toggle();
    toggle();
    end();
    expect(voice.isOn()).toBe(true);
    expect(starts()).toBe(3);
  });

  it('lets the person finish before it reads aloud, and does not hear itself', () => {
    const { sent, spoken, starts, toggle, hear, end, read, finishReading } = setup();
    toggle();
    hear('posso');
    read('Quero pagar.');
    expect(spoken).toEqual([]);
    hear('posso ajudar');
    end();
    expect(sent).toEqual(['Posso ajudar']);
    expect(spoken).toEqual(['Quero pagar.']);
    expect(starts()).toBe(1);
    finishReading();
    expect(starts()).toBe(2);
  });

  it('closes the microphone to read aloud when nobody is speaking, and opens it again', () => {
    const { voice, spoken, recognition, starts, toggle, end, read, finishReading } = setup();
    toggle();
    read('Boa tarde.');
    expect(recognition.stop).toHaveBeenCalled();
    expect(spoken).toEqual([]);
    end('no-speech', 'Nenhuma fala foi ouvida.');
    expect(spoken).toEqual(['Boa tarde.']);
    expect(voice.isOn()).toBe(true);
    expect(voice.status()).toContain('lendo');
    finishReading();
    expect(starts()).toBe(2);
  });

  it('reads aloud at once with the microphone off, and not at all when nobody asked for it', () => {
    const { spoken, recognition, isEnabled, read, toggle } = setup();
    read('Boa tarde.');
    read('Quero pagar.');
    expect(spoken).toEqual(['Boa tarde.', 'Quero pagar.']);

    isEnabled.set(false);
    toggle();
    read('Obrigado.');
    expect(spoken).toHaveLength(2);
    expect(recognition.stop).not.toHaveBeenCalled();
  });

  it('says what went wrong instead of trying for ever', () => {
    const { voice, starts, toggle, end } = setup();
    toggle();
    end('not-allowed', 'O navegador não autorizou o microfone.');
    expect(voice.isOn()).toBe(false);
    expect(voice.problem()).toBe('O navegador não autorizou o microfone.');
    expect(starts()).toBe(1);
    toggle();
    expect(voice.problem()).toBe('');
  });

  it('forgets what was being said and what was still to be read', () => {
    const { voice, sent, spoken, recognition, toggle, hear, read, settle } = setup();
    toggle();
    hear('não era');
    read('Boa tarde.');
    voice.clear();
    settle();
    expect(recognition.abort).toHaveBeenCalled();
    expect([voice.isOn(), sent, spoken]).toEqual([false, [], []]);
  });
});
