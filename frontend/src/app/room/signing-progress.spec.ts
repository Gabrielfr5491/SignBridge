import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { RoomChatMessage, SigningState } from './room.contracts';
import { SigningProgress } from './signing-progress';

function setup() {
  const messages = signal<readonly RoomChatMessage[]>([]);
  const states = signal<ReadonlyMap<string, SigningState>>(new Map());
  const other = signal<string | undefined>('other');
  const asked: string[] = [];
  const progress = TestBed.runInInjectionContext(
    () =>
      new SigningProgress({
        messages,
        states,
        self: () => 'me',
        other,
        whyNot: async ({ text }) => {
          asked.push(text);
          if (text === 'Sem conexão') throw new Error('offline');
          return `O avatar não tem sinal para “${text}”.`;
        },
      }),
  );
  TestBed.flushEffects();
  return {
    progress,
    other,
    asked,
    write: (text: string, senderId = 'me', kind = 'chat') =>
      messages.update((all) => [
        ...all,
        { messageId: text, senderId, kind, text } as RoomChatMessage,
      ]),
    report: async (messageId: string, state: SigningState) => {
      states.update((all) => new Map(all).set(messageId, state));
      TestBed.flushEffects();
      await Promise.resolve();
      await Promise.resolve();
    },
  };
}

describe('SigningProgress', () => {
  it('says when the avatar is behind and when it is done', async () => {
    const { progress, write, report } = setup();
    write('Bom dia');
    // Nothing is known yet, for example with a page of an older version on the other side.
    expect(progress.note()).toBe('');
    await report('Bom dia', 'signing');
    expect(progress.note()).toBe('O avatar está sinalizando “Bom dia”.');
    write('Tudo bem?');
    expect(progress.note()).toBe('O avatar está sinalizando “Bom dia”. Falta 1 mensagem.');
    write('O senhor pode sentar naquela cadeira ali e esperar um pouco');
    expect(progress.note()).toBe('O avatar está sinalizando “Bom dia”. Faltam 2 mensagens.');
    await report('Bom dia', 'signed');
    // The next one is on its way, so the text does not blink between the two.
    expect(progress.note()).toBe('O avatar está sinalizando “Tudo bem?”. Falta 1 mensagem.');
    await report('Tudo bem?', 'signed');
    expect(progress.note()).toBe(
      'O avatar está sinalizando “O senhor pode sentar naquela cadeira…”.',
    );
    await report('O senhor pode sentar naquela cadeira ali e esperar um pouco', 'signed');
    expect(progress.note()).toBe('O avatar terminou de sinalizar.');
  });

  it('says what went only as text and why, until the other person answers', async () => {
    const { progress, asked, write, report } = setup();
    write('Glúten');
    await report('Glúten', 'text-only');
    expect(progress.note()).toBe('“Glúten” foi só em texto. O avatar não tem sinal para “Glúten”.');
    write('Bom dia');
    await report('Bom dia', 'signed');
    write('Sem conexão');
    await report('Sem conexão', 'text-only');
    expect(progress.note()).toBe(
      'O avatar terminou de sinalizar. “Glúten” foi só em texto. O avatar não tem sinal para “Glúten”. “Sem conexão” foi só em texto.',
    );
    expect(asked).toEqual(['Glúten', 'Sem conexão']);

    write('Obrigado', 'other');
    expect(progress.note()).toBe('');
  });

  it('does not wait for the avatar of somebody who left', async () => {
    const { progress, other, write, report } = setup();
    write('Bom dia');
    await report('Bom dia', 'signing');
    write('Tudo bem?');
    other.set(undefined);
    TestBed.flushEffects();
    expect(progress.note()).toBe('');
    other.set('somebody else');
    TestBed.flushEffects();
    expect(progress.note()).toBe('');
    write('Boa tarde');
    await report('Boa tarde', 'signing');
    expect(progress.note()).toBe('O avatar está sinalizando “Boa tarde”.');
  });

  it('marks each message of this person, but not what the camera read', async () => {
    const { progress, write, report } = setup();
    const label = (messageId: string) => progress.label({ messageId } as RoomChatMessage);
    write('Quero pagar', 'me', 'signed');
    write('Bom dia');
    await report('Bom dia', 'signing');
    expect(progress.note()).toBe('O avatar está sinalizando “Bom dia”.');
    expect(label('Bom dia')).toBe('Sinalizando…');
    await report('Bom dia', 'signed');
    expect(label('Bom dia')).toBe('Sinalizada pelo avatar');
    await report('Bom dia', 'text-only');
    expect(label('Bom dia')).toBe('Só em texto');
    expect(label('Quero pagar')).toBe('');
  });
});
