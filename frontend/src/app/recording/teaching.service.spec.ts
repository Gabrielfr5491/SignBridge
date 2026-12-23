import { TestBed } from '@angular/core/testing';
import { Cloud } from '../account/cloud';
import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { ReadSign } from '../transport/sign-hub.service';
import { TRANSLATOR_CONSENT_VERSION } from './authorization';
import { handsDown, handsUp, payload } from './camera-frames.fixture';
import { storeCode, storedCode } from './contributor';
import { unpack } from './motion';
import { Teaching } from './teaching.service';

const code = 'cafed000-0000-4000-8000-00000000000a';
const pix = { gloss: 'PIX', text: 'Pix' };
const banco = { gloss: 'BANCO', text: 'Banco' };
const sign = (id: number, from: number, to = from + 1000): ReadSign => ({
  id,
  chosen: null,
  automatic: false,
  options: [pix, banco],
  from,
  to,
});
type Call = [op: string, code: string | null, arg: Record<string, unknown>];

describe('Teaching', () => {
  let teaching: Teaching;
  let fail: Partial<Record<string, string>>;
  let accepted: string | null;
  let now: number;
  const record = jest.fn(async (...[op]: Call): Promise<unknown> => {
    if (fail[op]) throw new Error(fail[op]);
    if (op === 'join') return code;
    if (op === 'next') return { translator: accepted, recorded: 0, remaining: 0, phrases: [] };
    return true;
  });
  const calls = (op: string) => record.mock.calls.filter((call) => call[0] === op);
  const settle = async () => {
    for (let i = 0; i < 20; i++) await Promise.resolve();
  };
  /** The camera sees this for some time, at 30 images per second. */
  const see = (milliseconds: number, frame: HolisticFramePayload = handsUp) => {
    for (const end = now + milliseconds; now < end; now += 33)
      teaching.see({ ...frame, timestampMs: now });
  };

  beforeEach(() => {
    jest.useFakeTimers();
    let ids = 0;
    Object.assign(crypto, { randomUUID: () => 'take-' + ++ids });
    localStorage.clear();
    record.mockClear();
    fail = {};
    accepted = TRANSLATOR_CONSENT_VERSION;
    now = 1000;
    TestBed.configureTestingModule({
      providers: [{ provide: Cloud, useValue: { configured: true, record } }],
    });
    teaching = TestBed.inject(Teaching);
  });
  afterEach(() => jest.useRealTimers());

  it('is off, remembers nothing and sends nothing until a person authorises it', async () => {
    storeCode(code);
    see(3000);
    teaching.hold([sign(1, 2000)]);
    teaching.teach(sign(1, 2000), pix);
    teaching.start(code);
    // What was signed before the authorisation is not used after it.
    teaching.hold([sign(1, 2000)]);
    teaching.teach(sign(1, 2000), pix);
    await settle();
    expect(record).not.toHaveBeenCalled();
  });

  it('sends only the movement, the name and the text of a sign the person chose', async () => {
    teaching.start(code);
    see(4000);
    teaching.hold([sign(1, 2000), sign(2, 3500)]);
    teaching.teach(sign(1, 2000), pix);
    await settle();
    expect(record).toHaveBeenCalledTimes(1);
    const [op, sender, arg] = record.mock.calls[0];
    expect([op, sender, Object.keys(arg)]).toEqual(['save', code, ['id', 'sign', 'text', 'data']]);
    expect(arg).toMatchObject({ sign: 'PIX', text: 'Pix' });
    const frames = unpack(arg['data'] as string);
    expect(frames.at(-1)!.time).toBeGreaterThan(1300);
    expect(frames.at(-1)!.time).toBeLessThan(1450); // the sign and 200 ms on each side
    expect(teaching.sent()).toBe(1);
  });

  it('changes and takes back what was sent, with the answer of the person', async () => {
    teaching.start(code);
    see(4000);
    teaching.hold([sign(1, 2000)]);
    teaching.teach(sign(1, 2000), pix);
    teaching.teach(sign(1, 2000), pix);
    await settle();
    expect(calls('save')).toHaveLength(1);
    teaching.teach(sign(1, 2000), banco);
    await settle();
    expect(record.mock.calls.map(([op, , arg]) => [op, arg['id'], arg['sign']])).toEqual([
      ['save', 'take-1', 'PIX'],
      ['undo', 'take-1', undefined],
      ['save', 'take-2', 'BANCO'],
    ]);
    expect(teaching.sent()).toBe(1);
    teaching.unteach(sign(1, 2000));
    await settle();
    expect(calls('undo')).toHaveLength(2);
    expect(teaching.sent()).toBe(0);
  });

  it('does not mix two signs when a new connection counts from one again', async () => {
    teaching.start(code);
    see(8000);
    teaching.hold([sign(1, 2000)]);
    teaching.hold([sign(1, 5000, 7000)]);
    teaching.teach(sign(1, 5000, 7000), pix);
    await settle();
    const frames = unpack(calls('save')[0][2]['data'] as string);
    expect(frames.at(-1)!.time).toBeGreaterThan(2200);
  });

  it('explains why a sign was not sent', async () => {
    teaching.start(code);
    see(4000, payload(-0.4, false));
    teaching.hold([sign(1, 2000)]);
    teaching.teach(sign(1, 2000), pix);
    await settle();
    expect(teaching.note()).toContain('“Pix” não foi enviado');
    expect(record).not.toHaveBeenCalled();
  });

  it('does not learn from the other person of the conversation', async () => {
    teaching.start(code);
    see(3000);
    teaching.turn.set(2);
    expect(teaching.learning()).toBe(false);
    see(3000);
    teaching.hold([sign(1, 5000)]);
    teaching.teach(sign(1, 5000), pix);
    teaching.turn.set(1);
    see(200);
    teaching.hold([sign(2, 5000)]);
    teaching.teach(sign(2, 5000), pix);
    await settle();
    expect(record).not.toHaveBeenCalled();
    expect(teaching.learning()).toBe(true);
  });

  it('stops and asks again when nobody is in front of the camera', async () => {
    teaching.start(code);
    see(3000);
    see(9000, { ...handsDown, poseWorldLandmarks: [] });
    expect(teaching.paused()).toBe(false);
    see(2000, { ...handsDown, poseWorldLandmarks: [] });
    expect(teaching.paused()).toBe(true);
    // Another person may be there now, so being seen is not enough.
    see(3000);
    teaching.hold([sign(1, 13500)]);
    teaching.teach(sign(1, 13500), pix);
    await settle();
    expect(record).not.toHaveBeenCalled();
    teaching.resume();
    see(3000);
    teaching.hold([sign(2, 19000)]);
    teaching.teach(sign(2, 19000), pix);
    await settle();
    expect(calls('save')).toHaveLength(1);
  });

  it('stops and asks again when nobody signs for five minutes, whoever has the turn', () => {
    teaching.start(code);
    see(4 * 60_000, handsDown);
    expect(teaching.paused()).toBe(false);
    teaching.turn.set(2);
    see(61_000);
    expect(teaching.paused()).toBe(true);
  });

  it('sends again by itself what did not arrive', async () => {
    teaching.start(code);
    see(4000);
    fail = { save: 'timeout' };
    teaching.hold([sign(1, 2000)]);
    teaching.teach(sign(1, 2000), pix);
    await settle();
    expect(teaching.sent()).toBe(0);
    expect(teaching.waiting()).toBe(1);
    fail = {};
    await jest.advanceTimersByTimeAsync(15_000);
    expect(teaching.sent()).toBe(1);
    expect(teaching.waiting()).toBe(0);
  });

  it('sends nothing more after it is turned off, except for what the person took back', async () => {
    teaching.start(code);
    see(6000);
    fail = { save: 'timeout', undo: 'timeout' };
    teaching.hold([sign(1, 2000), sign(2, 4000)]);
    teaching.teach(sign(1, 2000), pix);
    await settle();
    teaching.unteach(sign(1, 2000));
    teaching.teach(sign(2, 4000), pix);
    teaching.stop();
    record.mockClear();
    fail = {};
    await jest.advanceTimersByTimeAsync(15_000);
    expect(record.mock.calls.map(([op, , arg]) => [op, arg['id']])).toEqual([['undo', 'take-1']]);
    expect(teaching.code()).toBeNull();
    expect(teaching.sent()).toBe(0);
  });

  it('turns itself off when the code was deleted in another place', async () => {
    storeCode(code);
    teaching.start(code);
    see(4000);
    fail = { save: '404' };
    teaching.hold([sign(1, 2000)]);
    teaching.teach(sign(1, 2000), pix);
    await settle();
    expect(teaching.code()).toBeNull();
    expect(storedCode()).toBeNull();
    expect(teaching.note()).toContain('foi apagado');
  });

  it('keeps the code in this browser only when the person asks', async () => {
    const answers = { consent: true };
    await teaching.join({ answers, remember: false });
    expect(calls('join')).toEqual([['join', null, answers]]);
    expect(teaching.code()).toBe(code);
    expect(storedCode()).toBeNull();
    await teaching.join({ answers, remember: true });
    expect(storedCode()).toBe(code);
  });

  it('starts with a known person only after they accepted the text of the translator', async () => {
    storeCode(code);
    accepted = null;
    expect(await teaching.recognize()).toBe('agree');
    expect(teaching.code()).toBeNull();
    await teaching.agree({ answers: { consent: true }, remember: false });
    expect(calls('agree')).toEqual([['agree', code, { consent: true }]]);
    expect(teaching.code()).toBe(code);

    teaching.stop();
    accepted = TRANSLATOR_CONSENT_VERSION;
    expect(await teaching.recognize()).toBe('started');
    expect(teaching.code()).toBe(code);

    teaching.stop();
    fail = { next: '404' };
    expect(await teaching.recognize()).toBe('unknown');
    expect(storedCode()).toBeNull();
    expect(teaching.code()).toBeNull();
  });

  it('deletes everything from this person', async () => {
    storeCode(code);
    teaching.start(code);
    await teaching.erase();
    expect(calls('leave')).toEqual([['leave', code]]);
    expect(teaching.code()).toBeNull();
    expect(storedCode()).toBeNull();
  });

  it('stays on when the deletion did not work, so the person can try again', async () => {
    teaching.start(code);
    fail = { leave: 'timeout' };
    await expect(teaching.erase()).rejects.toThrow();
    expect(teaching.code()).toBe(code);
    fail = { leave: '404' };
    await teaching.erase();
    expect(teaching.code()).toBeNull();
  });
});
