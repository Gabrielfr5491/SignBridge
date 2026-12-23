import { computed, signal } from '@angular/core';
import { SignRuns } from '../translation/sign-runs';
import { ReadSign, SignReading, SignRun, SignSuggestion } from '../transport/sign-reading';

/** Time to read a message, and to stop it, before it goes to the other person by itself. */
export const SENDING_DELAY_MS = 3000;

/**
 * What a person signed since the last message: the sentences the site knows and the signs read one by one, in the order
 * they were made. It goes to the other person by itself only when nothing in it was a question.
 */
export class SignedMessage {
  private readonly runs: SignRuns;
  private readonly parts = signal<ReadonlyMap<string, string>>(new Map());
  readonly text = computed(() => [...this.parts().values()].filter(Boolean).join(' '));
  readonly signs: SignRuns['signs'];
  readonly unanswered: SignRuns['unanswered'];

  /** What the person chose for all the messages. */
  readonly sendsAlone = signal(true);
  /** Zero when this one waits for the person. Another number each time the time to stop it starts again. */
  readonly countdown = signal(0);
  readonly leavesAlone = computed(() => this.countdown() > 0);
  readonly sending = signal(false);
  readonly failed = signal(false);
  /** The person touched it, so only the person sends it. */
  private held = false;
  private counts = 0;
  private timer: ReturnType<typeof setTimeout> | undefined;
  /** Read while a message was on its way. */
  private late: ((gone: ReadonlySet<number>) => void)[] = [];

  constructor(
    private readonly reading: SignReading,
    language: () => string,
    private readonly deliver: (text: string) => Promise<void>,
  ) {
    this.runs = new SignRuns(reading, language);
    this.signs = this.runs.signs;
    this.unanswered = this.runs.unanswered;
  }

  addSentence(id: number, text: string): void {
    if (this.sending()) this.late.push(() => this.put(`sentence:${id}`, text));
    else this.put(`sentence:${id}`, text);
  }

  takeRun(run: SignRun): void {
    if (this.sending()) {
      this.late.push((gone) => {
        const signs = run.signs.filter((sign) => !gone.has(sign.id));
        if (signs.length === run.signs.length) this.keep(run);
        else if (signs.length) this.keep({ ...run, signs, text: this.runs.joined(signs) });
      });
    } else this.keep(run);
  }

  async choose(sign: ReadSign, option: SignSuggestion): Promise<void> {
    const run = await this.runs.choose(sign, option);
    if (run) this.keep(run);
  }

  async remove(sign: ReadSign): Promise<void> {
    const run = await this.runs.remove(sign);
    if (run) this.keep(run);
  }

  sendAlone(alone: boolean): void {
    this.sendsAlone.set(alone);
    this.held = false;
    this.wait();
  }

  hold(): void {
    if (!this.text() && !this.signs().length) return;
    this.held = true;
    this.wait();
  }

  send(): Promise<void> {
    return this.leave(true, this.text());
  }

  erase(): Promise<void> {
    return this.leave(true, '');
  }

  /** The connection dropped, and the server does not know these signs any more. What was decided is not lost. */
  keepAsText(): void {
    const text = this.text();
    this.clear();
    if (!text) return;
    this.held = true;
    this.put('before', text);
  }

  /** The person left the room. */
  clear(): void {
    this.runs.clear();
    this.parts.set(new Map());
    this.failed.set(false);
    this.held = false;
    this.late = [];
    this.wait();
  }

  private keep(run: SignRun): void {
    this.runs.take(run);
    this.put(`signs:${run.id}`, run.text);
  }

  private put(part: string, text: string): void {
    this.parts.update((parts) => new Map(parts).set(part, text));
    this.wait();
  }

  /** Counts from now, if the message can go by itself. */
  private wait(): void {
    clearTimeout(this.timer);
    const sure = this.text() !== '' && this.signs().every((sign) => sign.automatic);
    const alone = sure && this.sendsAlone() && !this.held && !this.failed();
    this.countdown.set(alone ? ++this.counts : 0);
    if (alone) this.timer = setTimeout(() => void this.leave(false, this.text()), SENDING_DELAY_MS);
  }

  private async leave(touched: boolean, text: string): Promise<void> {
    if (this.sending()) return;
    clearTimeout(this.timer);
    this.countdown.set(0);
    this.sending.set(true);
    const gone = new Set(this.signs().map((sign) => sign.id));
    let late: typeof this.late;
    try {
      // First, because the hand that touched the screen is already going down.
      const ended = this.reading.endMessage(touched);
      if (text) await this.deliver(text);
      await ended;
      late = this.late;
      this.clear();
    } catch {
      late = this.late;
      this.late = [];
      this.failed.set(true);
      gone.clear();
    } finally {
      this.sending.set(false);
    }
    for (const add of late) add(gone);
  }
}
