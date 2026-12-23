import { ComponentFixture, TestBed } from '@angular/core/testing';
import { signal } from '@angular/core';
import { Cloud } from '../account/cloud';
import {
  HolisticCaptureService,
  HolisticCaptureStartOptions,
} from '../vision/holistic-capture.service';
import { CONSENT_VERSION } from './authorization';
import { handsDown, handsUp } from './camera-frames.fixture';
import { unpack } from './motion';
import { RecordPageComponent } from './record-page';

const code = 'cafed000-0000-4000-8000-00000000000a';
const codeKey = 'signbridge.recorder.v1';
const phrases = [
  { id: 'ajuda', text: 'Preciso de ajuda.', subject: 'Pedidos', sign: null, takes: 2, mine: 0 },
  { id: 'agua', text: 'Quero água.', subject: 'Pedidos', sign: null, takes: 2, mine: 0 },
];
type Call = [op: string, code: string | null, arg?: Record<string, unknown>];

describe('Record page', () => {
  let fixture: ComponentFixture<RecordPageComponent>;
  let page: RecordPageComponent;
  let element: HTMLElement;
  let options: HolisticCaptureStartOptions;
  let record: jest.Mock<Promise<unknown>, Call>;
  let fail: Partial<Record<string, string>>;
  const camera = {
    workerReady: signal(true),
    workerStatus: signal('A câmera está bloqueada.'),
    delayMs: () => 0,
    start: jest.fn(async (started: HolisticCaptureStartOptions) => {
      options = started;
      return true;
    }),
    stop: jest.fn(),
  };
  const calls = (op: string) => record.mock.calls.filter((call) => call[0] === op);

  beforeEach(async () => {
    jest.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(null);
    let ids = 0;
    // jsdom has no randomUUID.
    Object.assign(crypto, { randomUUID: () => 'take-' + ++ids });
    localStorage.clear();
    fail = {};
    record = jest.fn(async (op: string) => {
      if (fail[op]) throw new Error(fail[op]);
      if (op === 'join') return code;
      if (op === 'next')
        return { recorded: 0, remaining: 2, phrases: phrases.map((phrase) => ({ ...phrase })) };
      return null;
    });
    await TestBed.configureTestingModule({
      imports: [RecordPageComponent],
      providers: [
        { provide: Cloud, useValue: { configured: true, record } },
        { provide: HolisticCaptureService, useValue: { createSession: () => camera } },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(RecordPageComponent);
    page = fixture.componentInstance;
    element = fixture.nativeElement;
    fixture.detectChanges();
  });
  afterEach(() => {
    jest.useRealTimers();
    jest.restoreAllMocks();
  });

  async function settle() {
    for (let i = 0; i < 20; i++) await Promise.resolve();
    fixture.detectChanges();
  }
  const text = () => element.textContent?.replace(/\s+/g, ' ') ?? '';

  /** Joins and opens the first phrase. From here on the test owns the clock. */
  async function open() {
    await page.resume(code);
    jest.useFakeTimers();
    page.ready();
    fixture.detectChanges();
  }
  function camera30(frame: typeof handsUp, milliseconds: number) {
    for (let t = 0; t < milliseconds; t += 33) {
      jest.advanceTimersByTime(33);
      options.onFrame(frame, performance.now());
    }
  }
  /** Counts down, signs for a second and lowers the hands. */
  async function sign() {
    if (page.phase() === 'idle') page.record();
    while (page.phase() !== 'signing') jest.advanceTimersByTime(100);
    camera30(handsDown, 300);
    camera30(handsUp, 1000);
    camera30(handsDown, 1000);
    await settle();
  }

  it('stores nothing before the person authorizes, then sends the accepted text version', async () => {
    const form = element.querySelector('form')!;
    expect(form.checkValidity()).toBe(false);
    for (const selector of ['[value=daily]', '[value=left]', '[name=consent]'])
      form.querySelector<HTMLInputElement>(selector)!.checked = true;
    expect(form.checkValidity()).toBe(false);
    form.querySelector<HTMLInputElement>('[name=adult]')!.checked = true;
    expect(form.checkValidity()).toBe(true);
    expect(record).not.toHaveBeenCalled();

    form.dispatchEvent(new Event('submit'));
    await settle();
    await new Promise((resolve) => setTimeout(resolve));
    expect(calls('join')).toEqual([
      [
        'join',
        null,
        {
          consent: true,
          adult: true,
          version: CONSENT_VERSION,
          use: 'daily',
          hand: 'left',
          region: '',
        },
      ],
    ]);
    expect(localStorage.getItem(codeKey)).toBe(code);
    expect(page.step()).toBe('camera');
  });

  it('records every take of a phrase without a click and sends only the movement', async () => {
    await open();
    expect(text()).toContain('Preciso de ajuda.');
    await sign();
    expect(page.phase()).toBe('saved');
    await sign();
    expect(page.phase()).toBe('complete');
    fixture.detectChanges();
    expect(text()).toContain('2 de 2 gravações');

    const saves = calls('save');
    expect(saves).toHaveLength(2);
    expect(saves[0][1]).toBe(code);
    expect(Object.keys(saves[0][2]!)).toEqual(['id', 'phrase', 'data']);
    expect(saves[0][2]!['phrase']).toBe('ajuda');
    expect(unpack(saves[0][2]!['data'] as string).length).toBeGreaterThan(15);
    expect(page.outbox.jobs()).toEqual([]);

    page.nextPhrase();
    fixture.detectChanges();
    expect(text()).toContain('Quero água.');
  });

  it('asks a slow device to read the images that are missing before the take is closed', async () => {
    await open();
    page.record();
    while (page.phase() !== 'signing') jest.advanceTimersByTime(100);
    const start = performance.now();
    expect(options.captureMode?.()).toBe('every');
    // Two seconds went by, and the results that arrive now are still from the first one.
    jest.advanceTimersByTime(2000);
    for (let t = 0; t < 1000; t += 66) options.onFrame(handsUp, start + t);
    page.endTake();
    expect(page.phase()).toBe('signing');
    for (let t = 1000; t < 2100; t += 66) options.onFrame(handsUp, start + t);
    await settle();
    expect(page.phase()).toBe('saved');
    const frames = unpack(calls('save')[0][2]!['data'] as string);
    expect(frames.at(-1)!.time).toBeGreaterThan(1800);
  });

  it('explains a failed take, tries again once and then waits for the person', async () => {
    await open();
    page.record();
    while (page.phase() !== 'signing') jest.advanceTimersByTime(100);
    camera30(handsDown, 5100);
    fixture.detectChanges();
    expect(page.phase()).toBe('problem');
    expect(text()).toContain('Não vi suas mãos se mexerem.');
    while (page.phase() !== 'signing') jest.advanceTimersByTime(100);
    camera30(handsDown, 5100);
    expect(page.phase()).toBe('idle');
    expect(calls('save')).toEqual([]);
  });

  it('keeps a take that could not be sent and sends it again on request', async () => {
    await open();
    fail = { save: '503' };
    await sign();
    expect(text()).toContain('1 para enviar. Não feche a página.');
    const leaving = new Event('beforeunload', { cancelable: true });
    window.dispatchEvent(leaving);
    expect(leaving.defaultPrevented).toBe(true);

    fail = {};
    await page.outbox.send();
    expect(page.outbox.jobs()).toEqual([]);
    const [first, second] = calls('save');
    expect(second[2]).toEqual(first[2]);
  });

  it('deletes on the server a take whose answer was lost', async () => {
    await open();
    fail = { save: 'timeout' };
    await sign();
    fail = {};
    page.undo();
    await settle();
    expect(calls('undo')).toEqual([['undo', code, { id: calls('save')[0][2]!['id'] }]]);
    expect(page.phrase()!.mine).toBe(0);
    expect(page.outbox.jobs()).toEqual([]);
  });

  it.each([
    ['507', 'O espaço para gravações acabou'],
    ['404', 'Este código foi apagado'],
  ])('stops the round when the service answers %s', async (status, message) => {
    await open();
    fail = { save: status };
    await sign();
    expect(page.step()).toBe('done');
    expect(page.outbox.jobs()).toEqual([]);
    expect(text()).toContain(message);
  });

  it('does not block the next takes when the service already has enough', async () => {
    await open();
    fail = { save: '409' };
    await sign();
    expect(page.outbox.jobs()).toEqual([]);
    expect(page.outbox.failed()).toBe(false);
  });

  it('asks for skipped phrases only after the others', async () => {
    await open();
    page.nextPhrase();
    page.nextPhrase();
    expect(page.step()).toBe('done');
    jest.useRealTimers();
    await page.nextRound();
    expect(calls('next').at(-1)![2]).toEqual({ limit: 8, skip: ['ajuda', 'agua'] });
  });

  it('deletes everything and forgets the code of this device', async () => {
    await open();
    jest.useRealTimers();
    await page.leave();
    await settle();
    expect(calls('leave')).toEqual([['leave', code]]);
    expect(localStorage.getItem(codeKey)).toBeNull();
    expect(text()).toContain('Suas gravações foram apagadas');
  });

  it('checks a typed code and tells when it does not exist', async () => {
    await page.resume('abc');
    expect(record).not.toHaveBeenCalled();
    expect(page.note()).toContain('Confira o código');
    fail = { next: '404' };
    await page.resume(' ' + code.toUpperCase() + ' ');
    expect(calls('next')[0][1]).toBe(code);
    expect(page.note()).toBe('Não encontramos gravações com esse código.');
    expect(localStorage.getItem(codeKey)).toBeNull();
  });

  it('returns to the start with the reason when the camera does not open', async () => {
    camera.start.mockResolvedValueOnce(false);
    await page.resume(code);
    expect(page.step()).toBe('start');
    expect(page.note()).toBe('A câmera está bloqueada.');
  });
});
