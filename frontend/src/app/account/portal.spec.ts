import { signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { Cloud } from './cloud';
import { PortalComponent } from './portal';

describe('Account purpose', () => {
  function setup(personal = false) {
    const session = signal<{ email: string; token: string; until: number } | null>(null);
    const cloud = {
      configured: true,
      session,
      login: jest.fn(async () => {
        session.set({
          email: 'teste@example.invalid',
          token: 'fixture',
          until: Date.now() + 10000,
        });
        return true;
      }),
      account: jest.fn(async (op: string) => {
        if (op === 'home') return { companies: [], slots: {}, admin: false };
        throw new Error('unexpected action');
      }),
      logout: jest.fn(async () => session.set(null)),
    };
    return TestBed.configureTestingModule({
      imports: [PortalComponent],
      providers: [
        provideRouter([]),
        { provide: Cloud, useValue: cloud },
        {
          provide: ActivatedRoute,
          useValue: {
            snapshot: {
              paramMap: convertToParamMap({}),
              queryParamMap: convertToParamMap(personal ? { purpose: 'personal' } : {}),
              fragment: null,
            },
          },
        },
      ],
    })
      .compileComponents()
      .then(() => ({ cloud, fixture: TestBed.createComponent(PortalComponent) }));
  }
  it('explains the business, personal and visitor paths before account creation', async () => {
    const { fixture, cloud } = await setup();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    expect(el.textContent).toContain('Organize o atendimento da sua empresa');
    expect(el.textContent).toContain('Criar uma conta não concede acesso');
    expect(el.querySelector('a[href="/convite"]')?.textContent).toContain('Tenho um convite');
    const personal = el.querySelector<HTMLInputElement>('input[value="personal"]')!;
    personal.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.accountPurpose()).toBe('personal');
    expect(el.textContent).toContain('O tradutor e a prática ficam disponíveis mesmo sem login');
    expect(el.textContent).toContain('treino pessoal do Tradutor ficam neste dispositivo');
    expect(cloud.login).not.toHaveBeenCalled();
    expect(cloud.account).not.toHaveBeenCalled();
    fixture.destroy();
  });
  it('routes the chosen purpose after login without granting a team role', async () => {
    const { fixture, cloud } = await setup(true);
    fixture.detectChanges();
    const page = fixture.componentInstance;
    const el = fixture.nativeElement as HTMLElement;
    const pw = el.querySelector<HTMLInputElement>('#account-password')!;
    pw.value = 'senha-ficticia';
    el.querySelector<HTMLButtonElement>('.password-toggle')!.click();
    fixture.detectChanges();
    expect(pw.type).toBe('text');
    await page.login('teste@example.invalid', pw);
    fixture.detectChanges();
    expect(cloud.login).toHaveBeenCalledWith('teste@example.invalid', 'senha-ficticia', false);
    expect(cloud.account).toHaveBeenCalledWith('home');
    expect(page.accountPurpose()).toBe('personal');
    const sections = el.querySelectorAll<HTMLElement>('.account-purpose-content > section');
    expect(sections[0].hidden).toBe(true);
    expect(sections[1].hidden).toBe(false);
    page.selectPurpose('team');
    fixture.detectChanges();
    expect(sections[0].hidden).toBe(false);
    expect(sections[1].hidden).toBe(true);
    expect(sections[0].textContent).toContain('peça ao gestor');
    expect(cloud.account.mock.calls).toEqual([['home']]);
    fixture.destroy();
  });
});
