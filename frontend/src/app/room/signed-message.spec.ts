import { ReadSign, SignReading, SignRun, SignSuggestion } from '../transport/sign-reading';
import { SENDING_DELAY_MS, SignedMessage } from './signed-message';

const option = (text: string): SignSuggestion => ({ gloss: text.toUpperCase(), text });
const doubt = (id: number): ReadSign => ({
  id,
  chosen: null,
  automatic: false,
  options: ['Banco', 'Pix'].map(option),
});
const sure = (id: number, text: string): ReadSign => ({
  id,
  chosen: option(text),
  automatic: true,
  options: [option(text)],
});
const run = (id: number, text: string, ...signs: ReadSign[]): SignRun => ({ id, text, signs });

describe('SignedMessage', () => {
  let sent: string[];
  let events: string[];
  let deliver: jest.Mock<Promise<void>, [string]>;
  let ending: Promise<void>;
  let message: SignedMessage;

  beforeEach(() => {
    jest.useFakeTimers();
    sent = [];
    events = [];
    ending = Promise.resolve();
    deliver = jest.fn(async (text: string) => {
      events.push('sent');
      sent.push(text);
    });
    const reading = {
      chooseSign: jest.fn(async () => null),
      removeSign: jest.fn(async () => null),
      endMessage: jest.fn((touched: boolean) => {
        events.push(touched ? 'ended by hand' : 'ended');
        return ending;
      }),
    } as unknown as SignReading;
    message = new SignedMessage(reading, () => 'pt-BR', deliver);
  });

  afterEach(() => jest.useRealTimers());

  const wait = (ms: number) => jest.advanceTimersByTimeAsync(ms);

  it('sends by itself what leaves no doubt, after the person had time to see it', async () => {
    message.addSentence(1, 'Quero abrir uma conta.');
    expect(message.text()).toBe('Quero abrir uma conta.');
    expect(message.leavesAlone()).toBe(true);
    await wait(SENDING_DELAY_MS - 1);
    expect(sent).toEqual([]);
    await wait(1);
    expect(sent).toEqual(['Quero abrir uma conta.']);
    expect(events).toEqual(['ended', 'sent']);
    expect(message.text()).toBe('');
    expect(message.leavesAlone()).toBe(false);
  });

  it('starts counting again when something else is read', async () => {
    message.addSentence(1, 'Boa tarde.');
    const first = message.countdown();
    await wait(SENDING_DELAY_MS - 1);
    message.takeRun(run(2, 'Banco', sure(3, 'Banco')));
    expect(message.countdown()).not.toBe(first);
    await wait(SENDING_DELAY_MS - 1);
    expect(sent).toEqual([]);
    await wait(1);
    expect(sent).toEqual(['Boa tarde. Banco']);
  });

  it('waits for the person when there is a question, also after the answer', async () => {
    message.addSentence(1, 'Boa tarde.');
    message.takeRun(run(2, '', doubt(3)));
    expect(message.leavesAlone()).toBe(false);
    await wait(10 * SENDING_DELAY_MS);
    expect(sent).toEqual([]);

    await message.choose(doubt(3), option('Pix'));
    expect(message.text()).toBe('Boa tarde. Pix');
    await wait(10 * SENDING_DELAY_MS);
    expect(sent).toEqual([]);

    await message.send();
    expect(sent).toEqual(['Boa tarde. Pix']);
    expect(events).toEqual(['ended by hand', 'sent']);
    expect(message.signs()).toEqual([]);
  });

  it('stops counting when the person touches it, and when it is turned off', async () => {
    message.addSentence(1, 'Boa tarde.');
    message.hold();
    message.addSentence(2, 'Quero pagar.');
    await wait(10 * SENDING_DELAY_MS);
    expect(sent).toEqual([]);
    await message.erase();
    expect(message.text()).toBe('');
    expect(events).toEqual(['ended by hand']);

    message.sendAlone(false);
    message.addSentence(3, 'Obrigado.');
    await wait(10 * SENDING_DELAY_MS);
    expect(sent).toEqual([]);
    message.sendAlone(true);
    await wait(SENDING_DELAY_MS);
    expect(sent).toEqual(['Obrigado.']);
  });

  it('does not hold the next message because of a touch when there was nothing to send', async () => {
    message.hold();
    message.addSentence(1, 'Boa tarde.');
    await wait(SENDING_DELAY_MS);
    expect(sent).toEqual(['Boa tarde.']);
  });

  it('keeps the message when it does not arrive', async () => {
    deliver.mockRejectedValueOnce(new Error('offline'));
    message.addSentence(1, 'Quero pagar.');
    await wait(SENDING_DELAY_MS);
    expect(message.text()).toBe('Quero pagar.');
    expect(message.failed()).toBe(true);
    await wait(10 * SENDING_DELAY_MS);
    expect(deliver).toHaveBeenCalledTimes(1);

    await message.send();
    expect(sent).toEqual(['Quero pagar.']);
    expect(message.failed()).toBe(false);
  });

  it('leaves for the next message what is read while this one is on its way', async () => {
    let end!: () => void;
    ending = new Promise((resolve) => (end = resolve));
    message.takeRun(run(1, 'Quero', sure(2, 'Quero')));
    await wait(SENDING_DELAY_MS);
    expect(sent).toEqual(['Quero']);

    // The server had read one more sign of the same row before it knew that the message was over.
    message.takeRun(run(1, 'Quero banco', sure(2, 'Quero'), sure(3, 'Banco')));
    message.addSentence(7, 'Obrigado.');
    end();
    await wait(0);
    expect(message.text()).toBe('Banco Obrigado.');
    expect(message.signs().map((sign) => sign.id)).toEqual([3]);
    await wait(SENDING_DELAY_MS);
    expect(sent).toEqual(['Quero', 'Banco Obrigado.']);
  });

  it('does not lose what was decided when the connection drops', async () => {
    message.addSentence(1, 'Boa tarde.');
    message.takeRun(run(1, 'Banco', sure(2, 'Banco'), doubt(3)));
    message.keepAsText();
    expect(message.signs()).toEqual([]);
    // The new connection counts signs and sentences from the beginning.
    message.takeRun(run(1, 'Pix', sure(2, 'Pix')));
    message.addSentence(1, 'Obrigado.');
    expect(message.text()).toBe('Boa tarde. Banco Pix Obrigado.');
    await wait(10 * SENDING_DELAY_MS);
    expect(sent).toEqual([]);
  });

  it('does not send a sentence twice', async () => {
    message.addSentence(1, 'Boa tarde.');
    message.addSentence(1, 'Boa tarde.');
    expect(message.text()).toBe('Boa tarde.');
  });
});
