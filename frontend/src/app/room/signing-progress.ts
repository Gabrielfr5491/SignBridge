import { computed, effect, signal, untracked } from '@angular/core';
import { RoomChatMessage, SigningState } from './room.contracts';

export interface SigningProgressSource {
  messages: () => readonly RoomChatMessage[];
  states: () => ReadonlyMap<string, SigningState>;
  /** Connection of the person who writes. */
  self: () => string | null;
  /** Connection of the person for whom the avatar signs. */
  other: () => string | undefined;
  whyNot: (message: RoomChatMessage) => Promise<string>;
}

const LABELS: Readonly<Record<SigningState, string>> = {
  signing: 'Sinalizando…',
  signed: 'Sinalizada pelo avatar',
  'text-only': 'Só em texto',
};

const LONGEST_QUOTE = 40;

function quote({ text }: RoomChatMessage): string {
  if (text.length <= LONGEST_QUOTE) return `“${text}”`;
  return `“${text.slice(0, LONGEST_QUOTE).replace(/\s+\S*$/, '')}…”`;
}

/** Tells whoever writes or speaks what the avatar on the other device is doing with it. */
export class SigningProgress {
  private readonly reasons = signal<ReadonlyMap<string, string>>(new Map());
  private readonly lastBeforeOther = signal<string | undefined>(undefined);

  /** What this person said since the last answer, as long as the same person is there to see it. */
  private readonly turn = computed(() => {
    const messages = this.source.messages();
    const start = Math.max(
      messages.map(({ senderId }) => senderId === this.source.self()).lastIndexOf(false),
      messages.findIndex(({ messageId }) => messageId === this.lastBeforeOther()),
    );
    // What the camera read was seen in signs, so the avatar does not repeat it.
    return messages.slice(start + 1).filter(({ kind }) => kind !== 'signed');
  });

  readonly note = computed(() => {
    const turn = this.turn();
    const states = turn.map(({ messageId }) => this.source.states().get(messageId));
    const known = states.map(Boolean).lastIndexOf(true);
    if (known < 0 || !this.source.other()) return '';
    const [current, ...waiting] = turn.filter(
      (_, index) => index > known || states[index] === 'signing',
    );
    const lines = turn
      .filter((_, index) => states[index] === 'text-only')
      .map((message) =>
        `${quote(message)} foi só em texto. ${this.reasons().get(message.messageId) ?? ''}`.trim(),
      );
    if (waiting.length)
      lines.unshift(
        waiting.length === 1 ? 'Falta 1 mensagem.' : `Faltam ${waiting.length} mensagens.`,
      );
    if (current) lines.unshift(`O avatar está sinalizando ${quote(current)}.`);
    else if (states.includes('signed')) lines.unshift('O avatar terminou de sinalizar.');
    return lines.join(' ');
  });

  constructor(private readonly source: SigningProgressSource) {
    effect(() => {
      source.other();
      this.lastBeforeOther.set(untracked(() => source.messages().at(-1)?.messageId));
    });
    const asked = new Set<string>();
    effect(() => {
      for (const message of this.turn()) {
        const { messageId } = message;
        if (source.states().get(messageId) !== 'text-only' || asked.has(messageId)) continue;
        asked.add(messageId);
        void untracked(() => source.whyNot(message))
          .then((reason) =>
            this.reasons.update((reasons) => new Map(reasons).set(messageId, reason)),
          )
          .catch(() => undefined);
      }
    });
  }

  label({ messageId }: RoomChatMessage): string {
    const state = this.source.states().get(messageId);
    return state ? LABELS[state] : '';
  }
}
