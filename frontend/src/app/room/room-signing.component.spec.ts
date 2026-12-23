import { signal } from '@angular/core';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { ReadSign, SignRun } from '../transport/sign-reading';
import { BilingualRoomService } from './bilingual-room.service';
import { RoomSigningComponent } from './room-signing.component';
import { SENDING_DELAY_MS, SignedMessage } from './signed-message';

const banco = { gloss: 'BANCO', text: 'Banco' };
const doubt: ReadSign = { id: 1, chosen: null, automatic: false, options: [banco] };
const question: SignRun = { id: 1, text: '', signs: [doubt] };

describe('RoomSigningComponent', () => {
  let fixture: ComponentFixture<RoomSigningComponent>;
  let signed: SignedMessage;
  let state: ReturnType<typeof signal<string>>;
  let deliver: jest.Mock<Promise<void>, [string]>;

  beforeEach(() => {
    jest.useFakeTimers();
    deliver = jest.fn(async () => undefined);
    state = signal('IDLE');
    const reading = {
      chooseSign: async () => ({
        ...question,
        text: 'Banco',
        signs: [{ ...doubt, chosen: banco }],
      }),
      endMessage: async () => undefined,
      findSigns: async () => [],
    };
    signed = new SignedMessage(reading as never, () => 'pt-BR', deliver);
    TestBed.configureTestingModule({
      imports: [RoomSigningComponent],
      providers: [
        {
          provide: BilingualRoomService,
          useValue: { ...reading, signed, readingState: state, readingLanguage: signal('pt-BR') },
        },
      ],
    });
    fixture = TestBed.createComponent(RoomSigningComponent);
    fixture.componentRef.setInput('live', true);
    fixture.componentRef.setInput('connected', true);
    fixture.detectChanges();
  });

  afterEach(() => jest.useRealTimers());

  const part = <T extends HTMLElement>(name: string): T | null => {
    fixture.detectChanges();
    return fixture.nativeElement.querySelector(`[data-testid="room-signing${name}"]`);
  };
  const status = () => part('-status')?.textContent?.trim();
  const wait = (ms: number) => jest.advanceTimersByTimeAsync(ms);

  it('tells the person what the camera sees while there is nothing to send', () => {
    expect(status()).toContain('Pode sinalizar');
    state.set('HANDS_OUT_OF_FRAME');
    expect(status()).toContain('Levante as mãos');
    state.set('DETECTING_SIGN');
    expect(status()).toBe('Lendo os sinais…');
    state.set('UNRECOGNIZED_SIGN');
    expect(status()).toContain('Não reconheci');
    expect(part('-send')).toBeNull();

    fixture.componentRef.setInput('live', false);
    expect(part('')).toBeNull();
  });

  it('shows the message and the time to stop it, and then sends it', async () => {
    signed.addSentence(1, 'Quero abrir uma conta.');
    expect(part('-text')?.textContent).toBe('Quero abrir uma conta.');
    expect(status()).toContain('Vai sozinha em 3 segundos');
    expect(part('-send')?.textContent?.trim()).toBe('Enviar agora');
    await wait(SENDING_DELAY_MS);
    expect(deliver).toHaveBeenCalledWith('Quero abrir uma conta.');
    expect(part('-text')).toBeNull();
    expect(status()).toContain('Pode sinalizar');
  });

  it('erases a wrong message before it leaves', async () => {
    signed.addSentence(1, 'Dia 1º.');
    part('-erase')!.click();
    await wait(10 * SENDING_DELAY_MS);
    expect(deliver).not.toHaveBeenCalled();
    expect(part('-text')).toBeNull();
  });

  it('waits for the person who touched it', async () => {
    signed.addSentence(1, 'Boa tarde.');
    part('')!.dispatchEvent(new Event('pointerdown'));
    expect(status()).toBe('Confira a mensagem e toque em Enviar.');
    await wait(10 * SENDING_DELAY_MS);
    expect(deliver).not.toHaveBeenCalled();
    part('-send')!.click();
    await wait(0);
    expect(deliver).toHaveBeenCalledWith('Boa tarde.');
  });

  it('asks about a doubt and says that it stays out until it has an answer', async () => {
    signed.takeRun(question);
    expect(part<HTMLButtonElement>('-send')!.disabled).toBe(true);
    signed.addSentence(1, 'Boa tarde.');
    expect(status()).toContain('Falta 1 sinal');
    fixture.nativeElement.querySelector('.sb-sign-options-list button').click();
    await wait(0);
    expect(part('-text')?.textContent).toBe('Banco Boa tarde.');
    expect(part<HTMLButtonElement>('-send')!.disabled).toBe(false);
  });

  it('keeps the message without a connection, also with the camera off', async () => {
    deliver.mockRejectedValueOnce(new Error('offline'));
    signed.addSentence(1, 'Boa tarde.');
    await wait(SENDING_DELAY_MS);
    expect(status()).toContain('Não foi possível enviar');
    expect(part('-send')?.textContent?.trim()).toBe('Enviar de novo');

    fixture.componentRef.setInput('live', false);
    fixture.componentRef.setInput('connected', false);
    expect(status()).toContain('Sem conexão');
    expect(part('-text')?.textContent).toBe('Boa tarde.');
    expect(part<HTMLButtonElement>('-send')!.disabled).toBe(true);
  });

  it('never sends by itself when the person prefers to send', async () => {
    part<HTMLInputElement>('-alone')!.click();
    signed.addSentence(1, 'Boa tarde.');
    await wait(10 * SENDING_DELAY_MS);
    expect(deliver).not.toHaveBeenCalled();
    expect(part('-send')?.textContent?.trim()).toBe('Enviar');
  });
});
