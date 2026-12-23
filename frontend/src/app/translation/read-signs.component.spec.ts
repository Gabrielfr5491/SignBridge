import { TestBed } from '@angular/core/testing';
import { ReadSign, SignHubService, SignSuggestion } from '../transport/sign-hub.service';
import { ReadSignsComponent } from './read-signs.component';

const option = (text: string): SignSuggestion => ({ gloss: text.toUpperCase(), text });
const sign = (id: number, chosen: string | null = null, automatic = false): ReadSign => ({
  id,
  chosen: chosen ? option(chosen) : null,
  automatic,
  options: ['Banco', 'Pix', 'Conta', 'Carro', 'Casa', 'Senha'].map(option),
});

describe('ReadSignsComponent', () => {
  async function open(signs: readonly ReadSign[]) {
    const findSigns = jest.fn(async () => [option('Boleto')] as readonly SignSuggestion[]);
    await TestBed.configureTestingModule({
      imports: [ReadSignsComponent],
      providers: [{ provide: SignHubService, useValue: { findSigns } }],
    }).compileComponents();
    const fixture = TestBed.createComponent(ReadSignsComponent);
    const element = fixture.nativeElement as HTMLElement;
    const show = (next: readonly ReadSign[]) => {
      fixture.componentRef.setInput('signs', next);
      fixture.detectChanges();
    };
    show(signs);
    const chosen = jest.fn();
    const removed = jest.fn();
    fixture.componentInstance.chosen.subscribe(chosen);
    fixture.componentInstance.removed.subscribe(removed);
    const buttons = (inside: string) => [
      ...element.querySelectorAll<HTMLButtonElement>(`${inside} button`),
    ];
    const options = () => buttons('.sb-sign-options-list').map((b) => b.textContent?.trim());
    const press = (text: string) => {
      buttons('')
        .find((b) => b.textContent?.trim() === text)!
        .click();
      fixture.detectChanges();
    };
    return { fixture, element, show, chosen, removed, options, press, findSigns };
  }

  it('asks the questions in the order the signs were made', async () => {
    const { chosen, options, press, show, element } = await open([
      sign(1, 'Eu', true),
      sign(2),
      sign(3),
    ]);
    expect(options()).toEqual(['Banco', 'Pix', 'Conta', 'Carro']);
    press('Pix');
    expect(chosen).toHaveBeenCalledWith({
      sign: expect.objectContaining({ id: 2 }),
      option: option('Pix'),
    });

    show([sign(1, 'Eu', true), sign(2, 'Pix'), sign(3)]);
    const row = [...element.querySelectorAll('.sb-read-sign')];
    expect(row.map((b) => b.getAttribute('aria-expanded'))).toEqual(['false', 'false', 'true']);
  });

  it('lets the person change a sign that was already decided', async () => {
    const { element, options, press } = await open([sign(1, 'Pix', true)]);
    expect(options()).toEqual([]);
    press('Pix');
    expect(element.textContent).toContain('Trocar “Pix” por:');
    expect(options()).toEqual(['Banco', 'Conta', 'Carro', 'Casa']);
    press('Pix');
    expect(options()).toEqual([]);
  });

  it('shows the less likely options only when asked', async () => {
    const { options, press, element } = await open([sign(1)]);
    press('Ver mais');
    expect(options()).toHaveLength(6);
    expect(element.textContent).not.toContain('Ver mais');
  });

  it('finds a sign by its name, once the person stops typing', async () => {
    jest.useFakeTimers();
    try {
      const { fixture, element, options, findSigns, chosen, press } = await open([sign(1)]);
      const input = element.querySelector<HTMLInputElement>('[data-testid="read-signs-search"]')!;
      for (const typed of ['b', 'bo']) {
        input.value = typed;
        input.dispatchEvent(new Event('input'));
      }
      await jest.advanceTimersByTimeAsync(300);
      fixture.detectChanges();
      expect(findSigns).toHaveBeenCalledTimes(1);
      expect(findSigns).toHaveBeenCalledWith('bo', 'pt-BR');
      expect(options()).toEqual(['Boleto']);
      press('Boleto');
      expect(chosen).toHaveBeenCalledWith(expect.objectContaining({ option: option('Boleto') }));
    } finally {
      jest.useRealTimers();
    }
  });

  it('takes back what was not a sign', async () => {
    const { removed, press } = await open([sign(1)]);
    press('Não era um sinal');
    expect(removed).toHaveBeenCalledWith(expect.objectContaining({ id: 1 }));
  });
});
