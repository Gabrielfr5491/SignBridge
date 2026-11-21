import { TestBed } from '@angular/core/testing';
import { SIGNBRIDGE_FETCH_FN } from '../translation/text-to-sign.service';
import { DEFAULT_TRIAGE_DISCLAIMER, MedicalTriageHttpResponse } from './medical-triage.service';
import { MedicalTriagePanelComponent } from './medical-triage-panel.component';

describe('MedicalTriagePanelComponent', () => {
  afterEach(() => {
    TestBed.resetTestingModule();
  });

  it('shows non-diagnostic disclaimer permanently, enforces LGPD consent, and requires human confirmation', async () => {
    const chestResponse: MedicalTriageHttpResponse = {
      region: 'LeftChest',
      distance: 0,
      regionRadius: 0.3,
      isColliding: true,
      painScore: 0.78,
      shouldAlert: true,
      requiresHumanConfirmation: true,
      disclaimer: DEFAULT_TRIAGE_DISCLAIMER,
      suggestedPrompt: 'Possível dor torácica esquerda — confirmar com o paciente.',
    };

    const fetchMock = jest.fn(async () => ({
      ok: true,
      status: 200,
      json: async () => chestResponse,
      text: async () => JSON.stringify(chestResponse),
    })) as unknown as typeof fetch;

    await TestBed.configureTestingModule({
      imports: [MedicalTriagePanelComponent],
      providers: [{ provide: SIGNBRIDGE_FETCH_FN, useValue: fetchMock }],
    }).compileComponents();

    const fixture = TestBed.createComponent(MedicalTriagePanelComponent);
    try {
      fixture.componentRef.setInput('apiBaseUrl', 'http://127.0.0.1:5050');
      fixture.detectChanges();

      const disclaimer = fixture.nativeElement.querySelector(
        '[data-testid="triage-disclaimer"]',
      ) as HTMLElement;
      expect(disclaimer.textContent).toContain('não realiza diagnóstico');

      const chestBtn = fixture.nativeElement.querySelector(
        '[data-testid="triage-demo-left-chest"]',
      ) as HTMLButtonElement;
      expect(chestBtn.disabled).toBe(true);

      const checkbox = fixture.nativeElement.querySelector(
        '[data-testid="triage-consent-checkbox"]',
      ) as HTMLInputElement;
      checkbox.checked = true;
      checkbox.dispatchEvent(new Event('change'));
      fixture.detectChanges();
      expect(chestBtn.disabled).toBe(false);

      chestBtn.click();
      await fixture.whenStable();
      fixture.detectChanges();

      expect(
        fixture.nativeElement.querySelector('[data-testid="triage-alert-banner"]')?.textContent,
      ).toContain('dor torácica esquerda');
      expect(
        fixture.nativeElement.querySelector('[data-testid="triage-confirmation-status"]')
          ?.textContent,
      ).toContain('Pendente');

      const confirmBtn = fixture.nativeElement.querySelector(
        '[data-testid="triage-confirm-btn"]',
      ) as HTMLButtonElement;
      confirmBtn.click();
      fixture.detectChanges();

      expect(
        fixture.nativeElement.querySelector('[data-testid="triage-confirmation-status"]')
          ?.textContent,
      ).toContain('Confirmado');
    } finally {
      fixture.destroy();
    }
  });
});
