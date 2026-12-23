import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { Cloud } from '../account/cloud';
import { handsUp } from './camera-frames.fixture';
import { pack, toFrame } from './motion';
import { ReviewPageComponent } from './review-page';
import list from './sign-list.json';

const frame = toFrame(handsUp, 0)!;
const data = pack([frame, { ...frame, time: 66 }]);
const phrases = [
  {
    id: 'ajuda',
    text: 'Preciso de ajuda.',
    subject: 'Pedidos',
    sign: null,
    people: 2,
    takes: 3,
    pending: 2,
    approved: 1,
  },
  {
    id: 'sinal-1',
    text: list[1][1],
    subject: 'Sinal',
    sign: list[1][0],
    people: 0,
    takes: 0,
    pending: 0,
    approved: 0,
  },
];
const signs = [
  { sign: 'BANCO&DINHEIRO', text: 'Banco', people: 1, takes: 2, pending: 1, approved: 1 },
];
const take = (id: string, signer: string, status = 'pending') => ({
  id,
  signer,
  status,
  use: 'daily',
  hand: 'left',
  region: 'BA',
  created: '2026-12-22T12:00:00Z',
});

describe('Review page', () => {
  let fixture: ComponentFixture<ReviewPageComponent>;
  let page: ReviewPageComponent;
  let takes: ReturnType<typeof take>[];
  let answers: Record<string, (arg: Record<string, unknown>) => unknown>;
  const recordings = jest.fn(async (op: string, arg: Record<string, unknown> = {}) =>
    answers[op]?.(arg),
  );
  const calls = (op: string) =>
    recordings.mock.calls.filter((call) => call[0] === op).map((call) => call[1]);

  async function setup(signedIn = true) {
    await TestBed.configureTestingModule({
      imports: [ReviewPageComponent],
      providers: [
        provideRouter([]),
        {
          provide: Cloud,
          useValue: { recordings, session: signal(signedIn ? { token: 't' } : null) },
        },
      ],
    }).compileComponents();
    fixture = TestBed.createComponent(ReviewPageComponent);
    page = fixture.componentInstance;
    await render();
  }
  async function render() {
    fixture.detectChanges();
    await fixture.whenStable();
    fixture.detectChanges();
  }
  const text = () => (fixture.nativeElement as HTMLElement).textContent!.replace(/\s+/g, ' ');

  beforeEach(() => {
    jest.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue(null);
    // The take plays in a loop, so the page would never be stable.
    jest.spyOn(window, 'requestAnimationFrame').mockReturnValue(0);
    recordings.mockClear();
    takes = [take('t1', 'ana'), take('t2', 'bia'), take('t3', 'ana', 'approved')];
    answers = {
      summary: () => ({ signers: 2, phrases, signs }),
      takes: () => takes,
      take: () => data,
    };
  });
  afterEach(() => jest.restoreAllMocks());

  it('asks for a team account before it reads anything', async () => {
    await setup(false);
    expect(text()).toContain('Esta área é da equipe.');
    expect(recordings).not.toHaveBeenCalled();
  });

  it('tells a signed-in account that is not from the team that it cannot review', async () => {
    answers['summary'] = () => {
      throw new Error('403');
    };
    await setup();
    expect(text()).toContain('Esta conta não pode conferir gravações.');
  });

  it('goes through what is waiting, one recording at a time', async () => {
    await setup();
    expect(text()).toContain('2 de 7');
    await page.open(phrases[0]);
    await render();
    expect(page.current()?.id).toBe('t1');
    expect(page.frames()).toHaveLength(2);
    expect(text()).toContain('Pessoa 1 · usa Libras no dia a dia · canhota · BA');
    await page.review('approved');
    expect(page.current()?.id).toBe('t2');
    await page.review('rejected');
    expect(calls('review')).toEqual([
      { id: 't1', status: 'approved' },
      { id: 't2', status: 'rejected' },
    ]);
    expect(page.current()).toBeNull();
    expect(page.note()).toBe('Tudo conferido aqui.');
  });

  it('reviews the signs that people confirmed in the translator, without the time of the conversation', async () => {
    takes = [{ ...take('t1', 'ana'), created: '2026-12-22T00:00:00+00:00' }];
    await setup();
    const tables = [...(fixture.nativeElement as HTMLElement).querySelectorAll('table')];
    expect(tables).toHaveLength(2);
    expect(tables[1].textContent).toContain('Sinal confirmado no tradutor');
    expect(text()).toContain('2 gravações aprovadas');
    tables[1].querySelector('button')!.click();
    await render();
    expect(calls('takes')).toEqual([{ sign: 'BANCO&DINHEIRO' }]);
    expect(page.current()?.id).toBe('t1');
    // In Bahia it was still the day before.
    expect(text()).toContain('Pessoa 1 · 22/12 Falta conferir');
    await page.review('approved');
    expect(calls('review')).toEqual([{ id: 't1', status: 'approved' }]);
  });

  it('deletes everything from one person', async () => {
    await setup();
    await page.open(phrases[0]);
    answers['remove'] = () => {
      takes = takes.filter((item) => item.signer !== 'ana');
    };
    await page.removePerson();
    expect(calls('remove')).toEqual([{ signer: 'ana' }]);
    expect(page.takes().map((item) => item.id)).toEqual(['t2']);
  });

  it('opens the next 100 avatar signs in the order of the list, without the ones already open', async () => {
    await setup();
    await page.addSigns();
    const [{ signs }] = calls('open') as [{ signs: { sign: string; text: string }[] }];
    expect(signs).toHaveLength(100);
    expect(signs.slice(0, 2)).toEqual([
      { sign: list[0][0], text: list[0][1] },
      { sign: list[2][0], text: list[2][1] },
    ]);
  });

  it('downloads all the pages in one file for the training tools', async () => {
    const pages = [[{ id: 'a' }, { id: 'b' }], [{ id: 'c' }], []];
    answers['export'] = () => pages.shift();
    let file: Blob | undefined;
    Object.assign(URL, {
      createObjectURL: (blob: Blob) => {
        file = blob;
        return 'blob:test';
      },
      revokeObjectURL: jest.fn(),
    });
    const click = jest.spyOn(HTMLAnchorElement.prototype, 'click').mockImplementation();
    await setup();
    await page.download();
    expect(calls('export')).toEqual([{ after: null }, { after: 'b' }, { after: 'c' }]);
    expect(click).toHaveBeenCalledTimes(1);
    const content = await new Promise<string>((resolve) => {
      const reader = new FileReader();
      reader.onload = () => resolve(String(reader.result));
      reader.readAsText(file!);
    });
    expect(JSON.parse(content)).toEqual({
      format: 'signbridge-recordings',
      version: 1,
      takes: [{ id: 'a' }, { id: 'b' }, { id: 'c' }],
    });
  });
});
