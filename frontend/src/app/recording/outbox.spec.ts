import { Cloud } from '../account/cloud';
import { Job, Outbox } from './outbox';

const save = (id: string, code = 'ana'): Job => ({
  op: 'save',
  code,
  arg: { id, sign: 'PIX', text: 'Pix', data: 'AAAA' },
});

describe('Outbox', () => {
  let answers: Record<string, string>;
  let release: (() => void) | undefined;
  let waits: boolean;
  const record = jest.fn(async (op: string, code: string, arg: { id: string }) => {
    if (waits) await new Promise<void>((resolve) => (release = resolve));
    const status = answers[arg.id] ?? answers[code];
    if (status) throw new Error(status);
    return op;
  });
  const closed = jest.fn();
  const done = jest.fn();
  const settle = async () => {
    for (let i = 0; i < 20; i++) await Promise.resolve();
  };
  const sent = () => record.mock.calls.map(([op, code, arg]) => `${op} ${code} ${arg.id}`);
  let outbox: Outbox;

  beforeEach(() => {
    answers = {};
    waits = false;
    jest.clearAllMocks();
    outbox = new Outbox({ record } as unknown as Cloud, { closed, done });
  });

  it('sends one take at a time, in order', async () => {
    waits = true;
    outbox.add(save('1'));
    outbox.add(save('2'));
    await settle();
    expect(sent()).toEqual(['save ana 1']);
    waits = false;
    release!();
    await settle();
    expect(sent()).toEqual(['save ana 1', 'save ana 2']);
    expect(done).toHaveBeenCalledTimes(2);
    expect(outbox.jobs()).toEqual([]);
  });

  it('keeps what did not arrive and sends it again when asked', async () => {
    answers = { 1: 'timeout' };
    outbox.add(save('1'));
    await settle();
    expect(outbox.failed()).toBe(true);
    expect(outbox.jobs()).toHaveLength(1);
    answers = {};
    await outbox.send();
    expect(outbox.failed()).toBe(false);
    expect(outbox.jobs()).toEqual([]);
  });

  it.each(['400', '403', '409', '413'])('drops a take refused with %s', async (status) => {
    answers = { 1: status };
    outbox.add(save('1'));
    outbox.add(save('2'));
    await settle();
    expect(outbox.jobs()).toEqual([]);
    expect(done.mock.calls.map(([job]) => job.arg.id)).toEqual(['2']);
    expect(closed).not.toHaveBeenCalled();
  });

  it('never sends a take that was undone while it waited', async () => {
    answers = { 1: 'timeout' };
    outbox.add(save('1'));
    await settle();
    outbox.add(save('2'));
    outbox.undo('ana', '2');
    answers = {};
    await outbox.send();
    expect(sent()).not.toContain('save ana 2');
    expect(sent().some((job) => job.startsWith('undo'))).toBe(false);
  });

  it('undoes on the server a take whose answer was lost', async () => {
    answers = { 1: 'timeout' };
    outbox.add(save('1'));
    await settle();
    answers = {};
    outbox.undo('ana', '1');
    await settle();
    expect(sent().slice(-2)).toEqual(['save ana 1', 'undo ana 1']);
  });

  it.each([
    ['507', 'full'],
    ['404', 'deleted'],
  ])('gives up on everything from one person after %s', async (status, reason) => {
    answers = { ana: status };
    waits = true;
    outbox.add(save('1'));
    outbox.add(save('2'));
    outbox.add(save('3', 'bia'));
    await settle();
    waits = false;
    release!();
    await settle();
    expect(closed.mock.calls).toEqual([[reason, 'ana']]);
    expect(sent()).toEqual(['save ana 1', 'save bia 3']);
    expect(outbox.jobs()).toEqual([]);
  });

  it('still deletes a take when there is no space for more', async () => {
    answers = { 2: '507' };
    waits = true;
    outbox.add(save('1'));
    outbox.add(save('2'));
    outbox.undo('ana', '1');
    outbox.add(save('3'));
    await settle();
    waits = false;
    release!();
    await settle();
    expect(sent()).toEqual(['save ana 1', 'save ana 2', 'undo ana 1']);
  });
});
