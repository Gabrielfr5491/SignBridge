import { computed, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import type { SpeechRecognitionService } from '../translation/speech-recognition.service';
import type { SpeechSynthesisService } from '../translation/speech-synthesis.service';

type Language = 'pt-BR' | 'en-US';
type Ears = Pick<
  SpeechRecognitionService,
  'isListening' | 'isOpen' | 'transcript' | 'errorMessage' | 'start' | 'stop' | 'abort'
>;
type Mouth = Pick<SpeechSynthesisService, 'isEnabled' | 'isSpeaking' | 'speakNext' | 'cancel'>;

/** The microphone and the voice of this device take turns, so that it does not write down what it says itself. */
export class RoomVoice {
  private readonly on = signal(false);
  private readonly wasOpen = signal(false);
  private readonly turnedItselfOff = signal(false);
  private readonly error = signal('');
  private readonly unread = signal<readonly { text: string; language: Language }[]>([]);
  private closing = false;

  /** It listens to one sentence after the other, until somebody turns it off or nobody speaks. */
  readonly isOn = this.on.asReadonly();
  readonly hearing = computed(() => this.ears.transcript());
  readonly problem = this.error.asReadonly();
  readonly status = computed(() => {
    if (!this.on())
      return this.turnedItselfOff()
        ? 'O microfone desligou sozinho. Toque em “Falar” para continuar.'
        : '';
    if (this.mouth.isSpeaking()) return 'O aparelho está lendo em voz alta e já volta a ouvir.';
    return this.wasOpen()
      ? 'Pode falar. Cada frase é enviada quando você faz uma pausa.'
      : 'Abrindo o microfone…';
  });

  constructor(
    private readonly ears: Ears,
    private readonly mouth: Mouth,
    private readonly language: () => Language,
    private readonly say: (sentence: string) => void,
  ) {
    inject(DestroyRef).onDestroy(() => this.clear());
    effect(() => {
      if (this.ears.isOpen()) this.wasOpen.set(true);
    });
    effect(() => {
      const unread = this.unread();
      if (this.ears.isListening()) {
        if (unread.length && !this.ears.transcript()) untracked(() => this.close());
      } else if (unread.length) {
        this.unread.set([]);
        untracked(() =>
          unread.forEach(({ text, language }) => this.mouth.speakNext(text, language)),
        );
      } else if (this.on() && !this.mouth.isSpeaking()) untracked(() => this.listen());
    });
  }

  toggle(): void {
    if (this.on()) return this.turnOff();
    this.mouth.cancel();
    this.unread.set([]);
    this.error.set('');
    this.turnedItselfOff.set(false);
    this.wasOpen.set(false);
    this.on.set(true);
  }

  /** What was already said is still sent. */
  turnOff(): void {
    this.on.set(false);
    if (this.ears.isListening()) this.close();
  }

  read(text: string, language: Language): void {
    if (this.mouth.isEnabled()) this.unread.update((unread) => [...unread, { text, language }]);
  }

  /** Forgets what is being said and what was still to be read. */
  clear(): void {
    this.on.set(false);
    this.closing = false;
    this.unread.set([]);
    this.error.set('');
    this.turnedItselfOff.set(false);
    this.ears.abort();
    this.mouth.cancel();
  }

  private close(): void {
    this.closing = true;
    this.ears.stop();
  }

  private listen(): void {
    this.ears.start(this.language(), (heard, error) => {
      const closed = this.closing;
      this.closing = false;
      if (heard) this.say(heard.charAt(0).toUpperCase() + heard.slice(1));
      if (closed || (heard && !error)) return;
      this.on.set(false);
      if (error && error !== 'no-speech') this.error.set(this.ears.errorMessage() ?? '');
      this.turnedItselfOff.set(!this.error());
    });
  }
}
