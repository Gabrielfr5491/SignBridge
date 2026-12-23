import { computed, inject, Injectable, signal } from '@angular/core';
import { Cloud } from '../account/cloud';
import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { ReadSign, SignSuggestion } from '../transport/sign-hub.service';
import { Authorization, TRANSLATOR_CONSENT_VERSION } from './authorization';
import { isStatus, storeCode, storedCode } from './contributor';
import {
  cutSign,
  FRAME_INTERVAL_MS,
  hasHand,
  MotionFrame,
  pack,
  TakeResult,
  toFrame,
} from './motion';
import { Outbox } from './outbox';

/** The server says when a sign was made a little after it. The movement stays in memory until then, and no longer. */
const MEMORY_MS = 30_000;
/** After this long without anybody in front of the camera, the next one may be another person. */
const AWAY_MS = 10_000;
const IDLE_MS = 5 * 60_000;
const RETRY_MS = 15_000;

interface HeldSign {
  from: number;
  cut: TakeResult | null;
  /** What was sent for it. */
  take?: { id: string; gloss: string };
}

/**
 * Lets the site learn from a conversation, only while the person who authorised it is the one signing. What leaves this
 * device is the movement of the signs that the person chose in the list, one by one.
 */
@Injectable({ providedIn: 'root' })
export class Teaching {
  private readonly cloud = inject(Cloud);
  readonly available = this.cloud.configured;

  /** The person who authorised it. Null while it is off, which is how every visit starts. */
  readonly code = signal<string | null>(null);
  /** Nobody was there for a while. It only goes on when the person says that they are still the one signing. */
  readonly paused = signal(false);
  /** Whose turn it is in the conversation. */
  readonly turn = signal<1 | 2>(1);
  private readonly teacher = signal<1 | 2>(1);
  readonly learning = computed(
    () => this.code() !== null && !this.paused() && this.turn() === this.teacher(),
  );
  readonly note = signal('');

  private readonly stored = signal<ReadonlySet<string>>(new Set());
  readonly sent = computed(() => this.stored().size);
  private readonly outbox = new Outbox(this.cloud, {
    done: (job) => {
      if (job.code !== this.code()) return;
      const stored = new Set(this.stored());
      if (job.op === 'save') stored.add(job.arg.id);
      else stored.delete(job.arg.id);
      this.stored.set(stored);
    },
    closed: (reason, code) => {
      if (reason === 'deleted' && storedCode() === code) storeCode(null);
      if (this.code() !== code) return;
      this.stop();
      this.note.set(
        reason === 'full'
          ? 'O espaço para guardar sinais acabou por agora. Obrigado pela ajuda!'
          : 'O seu código foi apagado, então o site parou de aprender.',
      );
    },
  });
  /** Signs that did not arrive because the connection failed. */
  readonly waiting = computed(() => (this.outbox.failed() ? this.outbox.jobs().length : 0));

  private frames: MotionFrame[] = [];
  private bodyAt: number | null = null;
  private handsAt: number | null = null;
  private readonly held = new Map<number, HeldSign>();
  private retry?: ReturnType<typeof setTimeout>;

  async join({ answers, remember }: Authorization): Promise<void> {
    const code = await this.cloud.record<string>('join', null, answers);
    if (remember) storeCode(code);
    this.start(code);
  }

  /** The person this browser knows says that they are the one signing. */
  async recognize(): Promise<'started' | 'agree' | 'unknown'> {
    const code = storedCode();
    if (!code) return 'unknown';
    try {
      const known = await this.cloud.record<{ translator: string | null }>('next', code, {
        limit: 0,
      });
      if (known.translator !== TRANSLATOR_CONSENT_VERSION) return 'agree';
    } catch (error) {
      if (!isStatus(error, 404)) throw error;
      storeCode(null);
      return 'unknown';
    }
    this.start(code);
    return 'started';
  }

  /** Someone who recorded at /gravar also authorises the translator. */
  async agree({ answers }: Authorization): Promise<void> {
    const code = storedCode();
    await this.cloud.record('agree', code, answers);
    if (code) this.start(code);
  }

  start(code: string): void {
    this.code.set(code);
    this.teacher.set(this.turn());
    this.stored.set(new Set());
    this.resume();
  }

  resume(): void {
    this.forget();
    this.note.set('');
    this.paused.set(false);
  }

  pause(): void {
    if (this.code() === null) return;
    this.forget();
    this.paused.set(true);
  }

  /** Nothing else is sent, except for the request to delete what the person took back. */
  stop(): void {
    this.forget();
    this.outbox.drop((job) => job.op === 'save');
    this.code.set(null);
    this.paused.set(false);
    this.note.set('');
  }

  /** Deletes every recording of this person, also the ones made at /gravar. */
  async erase(): Promise<void> {
    const code = this.code();
    if (!code) return;
    this.outbox.drop((job) => job.code === code);
    try {
      await this.cloud.record('leave', code);
    } catch (error) {
      if (!isStatus(error, 404)) throw error;
    }
    if (storedCode() === code) storeCode(null);
    this.stop();
  }

  /** Every camera result passes here, and none is kept unless the person who authorised it is signing. */
  see(payload: HolisticFramePayload): void {
    if (this.code() === null || this.paused()) return;
    const now = payload.timestampMs;
    const mine = this.turn() === this.teacher();
    const frame = toFrame(payload, now);
    this.bodyAt = frame || !mine ? now : (this.bodyAt ?? now);
    this.handsAt = mine && frame && hasHand(frame) ? now : (this.handsAt ?? now);
    if (now - this.bodyAt > AWAY_MS || now - this.handsAt > IDLE_MS) {
      this.pause();
      return;
    }
    if (!mine) {
      this.frames = [];
      return;
    }
    const last = this.frames.at(-1);
    if (!frame || (last && now - last.time < FRAME_INTERVAL_MS)) return;
    this.frames.push(frame);
    while (now - this.frames[0].time > MEMORY_MS) this.frames.shift();
  }

  /** Cuts the movement of each sign that the camera read, before it is forgotten. */
  hold(signs: readonly ReadSign[]): void {
    if (!this.learning()) return;
    for (const { id, from, to } of signs) {
      // A new connection counts the signs from one again.
      if (from === undefined || to === undefined || this.held.get(id)?.from === from) continue;
      this.held.set(id, { from, cut: cutSign(this.frames, from, to) });
    }
  }

  /** The person said which sign it was. */
  teach(sign: ReadSign, option: SignSuggestion): void {
    const code = this.code();
    const held = this.held.get(sign.id);
    if (!code || !this.learning() || !held?.cut || held.take?.gloss === option.gloss) return;
    this.note.set('');
    if ('problem' in held.cut) {
      this.note.set(
        `“${option.text}” não foi enviado: ` +
          (held.cut.problem === 'hands'
            ? 'a câmera perdeu suas mãos.'
            : 'este aparelho está lento para isso.'),
      );
      return;
    }
    this.unteach(sign);
    const id = crypto.randomUUID();
    held.take = { id, gloss: option.gloss };
    this.outbox.add({
      op: 'save',
      code,
      arg: { id, sign: option.gloss, text: option.text, data: pack(held.cut.frames) },
    });
    this.retryLater();
  }

  /** The person said that it was not this sign, or not a sign at all. */
  unteach(sign: ReadSign): void {
    const code = this.code();
    const held = this.held.get(sign.id);
    if (!code || !held?.take) return;
    this.outbox.undo(code, held.take.id);
    delete held.take;
    this.retryLater();
  }

  /** The signs left the screen, so nobody can answer or change them any more. */
  release(): void {
    this.held.clear();
  }

  private forget(): void {
    this.frames = [];
    this.bodyAt = this.handsAt = null;
    this.release();
  }

  private retryLater(): void {
    clearTimeout(this.retry);
    this.retry = setTimeout(() => {
      if (!this.outbox.failed()) return;
      void this.outbox.send();
      this.retryLater();
    }, RETRY_MS);
  }
}
