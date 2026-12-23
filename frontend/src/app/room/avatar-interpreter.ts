import { computed, DestroyRef, effect, inject, signal, untracked } from '@angular/core';
import type { QueuedClipItem } from '../avatar/animation-queue.controller';
import type { AvatarViewerComponent } from '../avatar/avatar-viewer.component';

/** What the other person said, and how to get its signs. */
export interface InterpreterTurn {
  text: string;
  signs: (stop: AbortSignal) => Promise<readonly QueuedClipItem[]>;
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
  /** The text that the avatar is signing now. */
  readonly signing = computed(() => (this.avatar()?.isPlayingQueue() ? this.latest() : ''));

  constructor(private readonly avatar: () => Avatar | undefined) {
    inject(DestroyRef).onDestroy(() => this.forget());
    effect(() => {
      const avatar = this.avatar();
      const [next, ...others] = this.waiting();
      if (!avatar || !next) return;
      if (avatar.isUnavailable()) this.waiting.set([]);
      else if (!avatar.isPlayingQueue() && !this.request()) {
        this.waiting.set(others);
        untracked(() => void this.sign(next));
      }
    });
  }

  add(...turns: readonly InterpreterTurn[]): void {
    this.waiting.update((waiting) => [...waiting, ...turns]);
  }

  /** Stops, and leaves nothing to repeat to whoever comes next. */
  clear(): void {
    this.forget();
    this.avatar()?.stopSequence();
    this.avatar()?.playSequence([]);
  }

  private forget(): void {
    this.request()?.abort();
    this.request.set(null);
    this.waiting.set([]);
  }

  private async sign(turn: InterpreterTurn): Promise<void> {
    const request = new AbortController();
    this.request.set(request);
    const timeout = setTimeout(() => request.abort(), LONGEST_WAIT_MS);
    // Without its signs the text is still on the screen.
    const queue = await turn.signs(request.signal).catch(() => []);
    clearTimeout(timeout);
    if (this.request() !== request) return;
    this.request.set(null);
    if (!queue.length) return;
    this.latest.set(turn.text);
    this.avatar()?.playSequence(queue);
  }
}
