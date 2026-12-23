import { computed, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import type { QueuedClipItem } from '../avatar/animation-queue.controller';
import type { AvatarViewerComponent } from '../avatar/avatar-viewer.component';
import type { SigningState } from './room.contracts';

/** What the other person said, and how to get its signs. */
export interface InterpreterTurn {
  text: string;
  signs: (stop: AbortSignal) => Promise<readonly QueuedClipItem[]>;
  /** Tells whoever said it when to go on. */
  report?: (state: SigningState) => void;
}

type Avatar = Pick<
  AvatarViewerComponent,
  'isUnavailable' | 'isPlayingQueue' | 'playSequence' | 'stopSequence'
>;

const LONGEST_WAIT_MS = 12_000;

/** Signs with the avatar what the other person says, one turn after the other. */
export class AvatarInterpreter {
  private readonly waiting = signal<readonly InterpreterTurn[]>([]);
  private readonly request = signal<AbortController | null>(null);
  private readonly latest = signal('');
  private finish: (() => void) | undefined;
  /** The text that the avatar is signing now. */
  readonly signing = computed(() => (this.avatar()?.isPlayingQueue() ? this.latest() : ''));

  constructor(private readonly avatar: () => Avatar | undefined) {
    inject(DestroyRef).onDestroy(() => this.forget());
    effect(() => {
      const avatar = this.avatar();
      const waiting = this.waiting();
      if (!avatar || avatar.isPlayingQueue()) return;
      const finish = this.finish;
      this.finish = undefined;
      untracked(() => finish?.());
      if (!waiting.length) return;
      if (avatar.isUnavailable()) {
        this.waiting.set([]);
        untracked(() => waiting.forEach(({ report }) => report?.('text-only')));
      } else if (!this.request()) {
        this.waiting.set(waiting.slice(1));
        untracked(() => void this.sign(waiting[0]));
      }
    });
  }

  add(...turns: readonly InterpreterTurn[]): void {
    this.waiting.update((waiting) => [...waiting, ...turns]);
  }

  /** Also what still waits. */
  stop(): void {
    this.forget();
    this.avatar()?.stopSequence();
  }

  /** Stops, and leaves nothing to repeat to whoever comes next. */
  clear(): void {
    this.stop();
    this.avatar()?.playSequence([]);
  }

  private forget(): void {
    this.request()?.abort();
    this.request.set(null);
    this.waiting.set([]);
  }

  private async sign({ text, signs, report }: InterpreterTurn): Promise<void> {
    const request = new AbortController();
    this.request.set(request);
    const timeout = setTimeout(() => request.abort(), LONGEST_WAIT_MS);
    // Without its signs the text is still on the screen.
    const queue = await signs(request.signal).catch(() => []);
    clearTimeout(timeout);
    if (this.request() !== request) return;
    this.request.set(null);
    report?.(queue.length ? 'signing' : 'text-only');
    if (!queue.length) return;
    this.latest.set(text);
    this.finish = () => report?.('signed');
    this.avatar()?.playSequence(queue);
  }
}
