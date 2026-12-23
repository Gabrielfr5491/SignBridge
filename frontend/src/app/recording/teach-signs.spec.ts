import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Cloud } from '../account/cloud';
import { TRANSLATOR_CONSENT_VERSION } from './authorization';
import { storeCode, storedCode } from './contributor';
import { TeachSignsComponent } from './teach-signs';
import { Teaching } from './teaching.service';

const code = 'cafed000-0000-4000-8000-00000000000a';

describe('Teach signs', () => {
  let fixture: ComponentFixture<TeachSignsComponent>;
  let element: HTMLElement;
  let teaching: Teaching;
  let fail: Partial<Record<string, string>>;
  let accepted: string | null;
  const record = jest.fn<Promise<unknown>, [string, string | null, object?]>(async (op) => {
    if (fail[op]) throw new Error(fail[op]);
    if (op === 'join') return code;
    if (op === 'next') return { translator: accepted };
    return true;
  });
  const calls = (op: string) => record.mock.calls.filter((call) => call[0] === op);
  const text = () => element.textContent!.replace(/\s+/g, ' ');
  const settle = async () => {
    await new Promise((resolve) => setTimeout(resolve));
    fixture.detectChanges();
  };
  const press = async (name: string) => {
    const button = [...element.querySelectorAll('button')].find(
      (candidate) => candidate.textContent?.trim() === name,
    );
    if (!button) throw new Error(`No button “${name}” in: ${text()}`);
    button.click();
    fixture.detectChanges();
    await settle();
  };
  const check = (...selectors: string[]) =>
    selectors.forEach(
      (selector) => (element.querySelector<HTMLInputElement>(selector)!.checked = true),
    );
  const dialog = () => element.querySelector('dialog')!;

  beforeEach(async () => {
    // jsdom does not open dialogs.
    Object.assign(HTMLDialogElement.prototype, {
      showModal(this: HTMLDialogElement) {
        this.open = true;
      },
      close(this: HTMLDialogElement) {
        this.open = false;
        this.dispatchEvent(new Event('close'));
      },
    });
    localStorage.clear();
    record.mockClear();
    fail = {};
    accepted = TRANSLATOR_CONSENT_VERSION;
    await TestBed.configureTestingModule({
      imports: [TeachSignsComponent],
      providers: [{ provide: Cloud, useValue: { configured: true, record } }],
    }).compileComponents();
    teaching = TestBed.inject(Teaching);
    fixture = TestBed.createComponent(TeachSignsComponent);
    fixture.componentRef.setInput('live', true);
    element = fixture.nativeElement as HTMLElement;
    fixture.detectChanges();
  });

  it('only shows up when there are signs to choose, or while it is on', () => {
    expect(element.hidden).toBe(true);
    fixture.componentRef.setInput('offered', true);
    fixture.detectChanges();
    expect(element.hidden).toBe(false);
    fixture.componentRef.setInput('offered', false);
    teaching.start(code);
    fixture.detectChanges();
    expect(element.hidden).toBe(false);
    expect(text()).toContain('O site está aprendendo com você · 0 sinais enviados');
  });

  it('starts only after the person read the text, answered and checked both boxes', async () => {
    await press('Ajudar o site a aprender');
    expect(dialog().open).toBe(true);
    expect(text()).toContain('O que não guardamos: o vídeo, o som e o resto da conversa.');
    const form = element.querySelector('form')!;
    check('[value=daily]', '[value=left]', '[name=consent]');
    expect(form.checkValidity()).toBe(false);
    check('[name=adult]');
    expect(form.checkValidity()).toBe(true);
    expect(record).not.toHaveBeenCalled();

    await press('Autorizar e ligar');
    expect(calls('join')).toEqual([
      [
        'join',
        null,
        {
          consent: true,
          adult: true,
          version: TRANSLATOR_CONSENT_VERSION,
          use: 'daily',
          hand: 'left',
          translator: true,
        },
      ],
    ]);
    expect(teaching.learning()).toBe(true);
    expect(text()).toContain(code);
    expect(storedCode()).toBeNull();
    await press('Voltar à conversa');
    expect(dialog().open).toBe(false);
  });

  it('asks a person this browser remembers if they are the one signing', async () => {
    storeCode(code);
    await press('Ajudar o site a aprender');
    expect(text()).toContain('É você?');
    await press('Sou eu');
    expect(teaching.code()).toBe(code);
    expect(dialog().open).toBe(false);
  });

  it('asks who only recorded at /gravar to accept the text of the translator', async () => {
    storeCode(code);
    accepted = null;
    await press('Ajudar o site a aprender');
    await press('Sou eu');
    expect(teaching.code()).toBeNull();
    expect(element.querySelector('[name=use]')).toBeNull();
    check('[name=consent]', '[name=adult]');
    await press('Autorizar e ligar');
    expect(calls('agree')[0]).toEqual([
      'agree',
      code,
      { consent: true, adult: true, version: TRANSLATOR_CONSENT_VERSION, translator: true },
    ]);
    expect(teaching.code()).toBe(code);
  });

  it('does not forget the owner of the device when another person helps', async () => {
    storeCode(code);
    await press('Ajudar o site a aprender');
    await press('Sou outra pessoa');
    expect(element.querySelector('[name=remember]')).toBeNull();
    check('[value=daily]', '[value=right]', '[name=consent]', '[name=adult]');
    await press('Autorizar e ligar');
    expect(calls('join')).toHaveLength(1);
    expect(storedCode()).toBe(code);
  });

  it('starts over when the remembered code does not exist any more', async () => {
    storeCode(code);
    fail = { next: '404' };
    await press('Ajudar o site a aprender');
    await press('Sou eu');
    expect(text()).toContain('O código que este aparelho lembrava foi apagado.');
    expect(element.querySelector('[name=remember]')).not.toBeNull();
  });

  it('explains when the service does not answer, and stays off', async () => {
    fail = { join: '429' };
    await press('Ajudar o site a aprender');
    check('[value=daily]', '[value=right]', '[name=consent]', '[name=adult]');
    await press('Autorizar e ligar');
    expect(text()).toContain('Muitas pessoas estão entrando agora.');
    expect(teaching.code()).toBeNull();
  });

  it('asks if it is still the same person after a pause', async () => {
    teaching.start(code);
    teaching.pause();
    fixture.detectChanges();
    expect(text()).toContain('O site parou de aprender. Ainda é você?');
    await press('Sim, continuar');
    expect(teaching.learning()).toBe(true);
    teaching.pause();
    fixture.componentRef.setInput('live', false);
    fixture.detectChanges();
    expect(text()).toContain('porque a câmera foi desligada');
    expect(text()).not.toContain('Sim, continuar');
  });

  it('turns off with one touch after opening', async () => {
    teaching.start(code);
    fixture.detectChanges();
    await press('Ver ou desligar');
    await press('Desligar');
    expect(teaching.code()).toBeNull();
    expect(dialog().open).toBe(false);
  });

  it('deletes everything only after a second question, and says so', async () => {
    teaching.start(code);
    fixture.detectChanges();
    await press('Ver ou desligar');
    await press('Apagar o que enviei');
    expect(calls('leave')).toEqual([]);
    await press('Sim, apagar tudo');
    expect(calls('leave')).toEqual([['leave', code]]);
    expect(text()).toContain('Tudo foi apagado');
    expect(element.hidden).toBe(false);
    await press('Voltar à conversa');
    expect(element.hidden).toBe(true);
  });
});
