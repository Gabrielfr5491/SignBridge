import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { QueuedClipItem } from '../avatar/animation-queue.controller';
import { AvatarInterpreter } from './avatar-interpreter';

describe('AvatarInterpreter', () => {
  function setup() {
    const isPlayingQueue = signal(false);
    const isUnavailable = signal(false);
    const signed: string[] = [];
    const interpreter = TestBed.runInInjectionContext(
      () =>
        new AvatarInterpreter(() => ({
          isPlayingQueue,
          isUnavailable,
          playSequence: (queue) => {
            if (queue.length) signed.push(queue.map(({ label }) => label).join(' '));
            isPlayingQueue.set(queue.length > 0);
          },
          stopSequence: () => isPlayingQueue.set(false),
        })),
    );
    const settle = async () => {
      for (let i = 0; i < 4; i++) {
        TestBed.flushEffects();
        await Promise.resolve();
      }
    };
    const asked: string[] = [];
    const reports: string[] = [];
    const requests = new Map<
      string,
      {
        stop: AbortSignal;
        resolve: (queue: QueuedClipItem[]) => void;
        reject: (error: Error) => void;
      }
    >();
    return {
      interpreter,
      isUnavailable,
      signed,
      asked,
      reports,
      say: async (...texts: string[]) => {
        interpreter.add(
          ...texts.map((text) => ({
            text,
            report: (state: string) => reports.push(`${text}: ${state}`),
            signs: (stop: AbortSignal) =>
              new Promise<QueuedClipItem[]>((resolve, reject) => {
                asked.push(text);
                requests.set(text, { stop, resolve, reject });
              }),
          })),
        );
        await settle();
      },
      stopped: (text: string) => requests.get(text)!.stop.aborted,
      answer: async (text: string, ...labels: string[]) => {
        requests.get(text)!.resolve(labels.map((label) => ({ label }) as QueuedClipItem));
        await settle();
      },
      fail: async (text: string) => {
        requests.get(text)!.reject(new Error('Sem conexão'));
        await settle();
      },
      finish: async () => {
        isPlayingQueue.set(false);
        await settle();
      },
      settle,
    };
  }

  it('signs one turn after the other, without cutting the one before', async () => {
    const { interpreter, signed, asked, reports, say, answer, finish } = setup();
    await say('Bom dia', 'Tudo bem?');
    expect(asked).toEqual(['Bom dia']);
    await answer('Bom dia', 'BOM_DIA');
    await say('Espere aqui');
    expect(signed).toEqual(['BOM_DIA']);
    expect(interpreter.signing()).toBe('Bom dia');

    await finish();
    expect(interpreter.signing()).toBe('');
    await answer('Tudo bem?', 'TUDO_BEM');
    await finish();
    await answer('Espere aqui', 'ESPERAR', 'AQUI');
    expect(signed).toEqual(['BOM_DIA', 'TUDO_BEM', 'ESPERAR AQUI']);
    // So whoever wrote knows when to go on.
    expect(reports).toEqual([
      'Bom dia: signing',
      'Bom dia: signed',
      'Tudo bem?: signing',
      'Tudo bem?: signed',
      'Espere aqui: signing',
    ]);
  });

  it('goes on to the next turn when one has no signs or they do not arrive', async () => {
    const { signed, reports, say, answer, fail } = setup();
    await say('Sem sinal', 'Sem conexão', 'Obrigado');
    await answer('Sem sinal');
    await fail('Sem conexão');
    await answer('Obrigado', 'OBRIGADO');
    expect(signed).toEqual(['OBRIGADO']);
    expect(reports).toEqual([
      'Sem sinal: text-only',
      'Sem conexão: text-only',
      'Obrigado: signing',
    ]);
  });

  it('asks for nothing when the device cannot show the avatar', async () => {
    const { asked, reports, isUnavailable, say, settle } = setup();
    isUnavailable.set(true);
    await say('Bom dia', 'Tudo bem?');
    isUnavailable.set(false);
    await settle();
    expect(asked).toEqual([]);
    expect(reports).toEqual(['Bom dia: text-only', 'Tudo bem?: text-only']);
  });

  it('forgets the conversation, also what was still on its way', async () => {
    const { interpreter, signed, asked, say, stopped, answer } = setup();
    await say('Bom dia', 'Tudo bem?');
    interpreter.clear();
    expect(stopped('Bom dia')).toBe(true);
    await answer('Bom dia', 'BOM_DIA');
    expect(signed).toEqual([]);

    await say('Olá');
    await answer('Olá', 'OLÁ');
    expect(signed).toEqual(['OLÁ']);
    expect(asked).toEqual(['Bom dia', 'Olá']);
  });
});
