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
  'isUnavailable' | 'isPlayingQueue' | 'playbackError' | 'prepare' | 'playSequence' | 'stopSequence'
>;

const LONGEST_WAIT_MS = 12_000;

/** Signs with the avatar what the other person says, one turn after the other. */
export class AvatarInterpreter {
  private readonly waiting = signal<readonly InterpreterTurn[]>([]);
  private readonly request = signal<{ turn: InterpreterTurn; stop: AbortController } | null>(null);
  private readonly next = signal<{
    turn: InterpreterTurn;
    queue: readonly QueuedClipItem[];
  } | null>(null);
  private readonly current = signal<InterpreterTurn | null>(null);
  /** The text that the avatar is signing now. */
  readonly signing = computed(() =>
    this.avatar()?.isPlayingQueue() ? (this.current()?.text ?? '') : '',
  );

  constructor(private readonly avatar: () => Avatar | undefined) {
    inject(DestroyRef).onDestroy(() => this.forget());
    // The signs of the next turn arrive while the avatar is still busy, so that there is no wait in between.
    effect(() => {
      const avatar = this.avatar();
      const waiting = this.waiting();
      if (!avatar || !waiting.length || this.request() || this.next()) return;
      if (avatar.isUnavailable()) {
        this.waiting.set([]);
        untracked(() => waiting.forEach(({ report }) => report?.('text-only')));
      } else {
        this.waiting.set(waiting.slice(1));
        untracked(() => void this.ask(waiting[0]));
      }
    });
    effect(() => {
      const avatar = this.avatar();
      const next = this.next();
      if (!avatar || avatar.isPlayingQueue()) return;
      untracked(() => {
        const failed = avatar.isUnavailable() || avatar.playbackError();
        this.current()?.report?.(failed ? 'text-only' : 'signed');
        this.current.set(next?.turn ?? null);
        if (!next) return;
        this.next.set(null);
        next.turn.report?.('signing');
        avatar.playSequence(next.queue);
      });
    });
  }

  add(...turns: readonly InterpreterTurn[]): void {
    this.waiting.update((waiting) => [...waiting, ...turns]);
  }

  /** Also what still waits. */
  stop(): void {
    const left = [this.next()?.turn, this.request()?.turn, ...this.waiting()];
    this.forget();
    this.avatar()?.stopSequence();
    left.forEach((turn) => turn?.report?.('text-only'));
  }

  /** Stops, and leaves nothing to repeat to whoever comes next. */
  clear(): void {
    this.stop();
    this.avatar()?.playSequence([]);
  }

  private forget(): void {
    this.request()?.stop.abort();
    this.request.set(null);
    this.next.set(null);
    this.waiting.set([]);
  }

  private async ask(turn: InterpreterTurn): Promise<void> {
    const request = { turn, stop: new AbortController() };
    this.request.set(request);
    const timeout = setTimeout(() => request.stop.abort(), LONGEST_WAIT_MS);
    // Without its signs the text is still on the screen.
    const queue = await turn.signs(request.stop.signal).catch(() => []);
    clearTimeout(timeout);
    if (this.request() !== request) return;
    this.request.set(null);
    if (!queue.length) return turn.report?.('text-only');
    this.avatar()?.prepare(queue);
    this.next.set({ turn, queue });
  }
}
