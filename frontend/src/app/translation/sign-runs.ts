import { computed, signal } from '@angular/core';
import { ReadSign, SignReading, SignRun, SignSuggestion } from '../transport/sign-reading';

/** The signs read one by one in the message being written, and what the person answered about them. */
export class SignRuns {
  private readonly runs = signal<readonly SignRun[]>([]);
  readonly signs = computed(() => this.runs().flatMap((run) => run.signs));
  readonly unanswered = computed(() => this.signs().filter((sign) => !sign.chosen).length);

  constructor(
    private readonly reading: SignReading,
    private readonly language: () => string,
  ) {}

  /** The camera read more signs, or the server decided some of them again after an answer. */
  take(run: SignRun): void {
    this.runs.update((runs) =>
      runs.some((known) => known.id === run.id)
        ? runs.map((known) => (known.id === run.id ? run : known))
        : [...runs, run],
    );
  }

  /** Shows the answer at once. The run comes back when the server puts it together, or null if it is gone. */
  choose(sign: ReadSign, option: SignSuggestion): Promise<SignRun | null> {
    const answer = { ...sign, chosen: option, automatic: false };
    return this.change(
      sign,
      (signs) => signs.map((other) => (other.id === sign.id ? answer : other)),
      option.spelled
        ? this.reading.chooseWord(sign.id, option.text, this.language())
        : this.reading.chooseSign(sign.id, option.gloss, this.language()),
    );
  }

  remove(sign: ReadSign): Promise<SignRun | null> {
    return this.change(
      sign,
      (signs) => signs.filter((other) => other.id !== sign.id),
      this.reading.removeSign(sign.id, this.language()),
    );
  }

  has(sign: ReadSign): boolean {
    return this.signs().some((other) => other.id === sign.id);
  }

  clear(): void {
    this.runs.set([]);
  }

  private async change(
    sign: ReadSign,
    edit: (signs: readonly ReadSign[]) => readonly ReadSign[],
    decided: Promise<SignRun | null>,
  ): Promise<SignRun | null> {
    const run = this.runs().find((known) => known.signs.some((other) => other.id === sign.id));
    if (!run) return null;
    const signs = edit(run.signs);
    this.take({ ...run, signs });
    const updated = await decided;
    if (!this.runs().some((known) => known.id === run.id)) return null;
    return updated ?? { ...run, signs, text: this.joined(signs) };
  }

  /** Only for when the server is away: the words side by side, "Quero" and "Banco" as "Quero banco". */
  joined(signs: readonly ReadSign[]): string {
    return signs
      .flatMap((sign) => (sign.chosen ? [sign.chosen] : []))
      .map((chosen, index) => (index ? this.insideSentence(chosen) : chosen.text))
      .join(' ');
  }

  /** "Banco" is written with a capital letter only on its button. Names and "CPF" always are. */
  insideSentence({ text, spelled }: SignSuggestion): string {
    return this.language() !== 'pt-BR' || spelled || /^\p{Lu}{2}/u.test(text)
      ? text
      : text.charAt(0).toLocaleLowerCase('pt-BR') + text.slice(1);
  }
}
