import { ChangeDetectionStrategy, Component, effect, inject, input, signal } from '@angular/core';
import { RoomTriageAlert } from '../room/room.contracts';
import {
  buildTriagePresetPayload,
  DEFAULT_TRIAGE_DISCLAIMER,
  MedicalTriageService,
  TriagePresetKey,
} from './medical-triage.service';

export interface TriageDisplayState {
  region: string;
  painScore: number;
  shouldAlert: boolean;
  requiresHumanConfirmation: boolean;
  disclaimer: string;
  suggestedPrompt: string | null;
}

@Component({
  selector: 'sb-medical-triage-panel',
  standalone: true,
  templateUrl: './medical-triage-panel.component.html',
  styleUrl: './medical-triage-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class MedicalTriagePanelComponent {
  private readonly triageService = inject(MedicalTriageService);

  readonly apiBaseUrl = input.required<string>();
  readonly liveAlert = input<RoomTriageAlert | null>(null);

  readonly consentAccepted = signal(false);
  readonly isEvaluating = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly humanConfirmed = signal(false);
  readonly disclaimerText = signal(DEFAULT_TRIAGE_DISCLAIMER);
  readonly evaluation = signal<TriageDisplayState | null>(null);

  private lastLiveAlertTimestamp = 0;

  constructor() {
    effect(() => {
      const incoming = this.liveAlert();
      if (!incoming || incoming.timestampMs === this.lastLiveAlertTimestamp) {
        return;
      }
      this.lastLiveAlertTimestamp = incoming.timestampMs;
      this.disclaimerText.set(incoming.disclaimer || DEFAULT_TRIAGE_DISCLAIMER);
      this.evaluation.set({
        region: incoming.region,
        painScore: incoming.painScore,
        shouldAlert: incoming.shouldAlert,
        requiresHumanConfirmation: incoming.requiresHumanConfirmation,
        disclaimer: incoming.disclaimer || DEFAULT_TRIAGE_DISCLAIMER,
        suggestedPrompt: incoming.suggestedPrompt ?? null,
      });
      this.humanConfirmed.set(false);
    });
  }

  onConsentToggle(event: Event): void {
    const checked = (event.target as HTMLInputElement).checked;
    this.consentAccepted.set(checked);
    this.errorMessage.set(null);
  }

  async evaluatePreset(preset: TriagePresetKey): Promise<void> {
    if (!this.consentAccepted()) {
      this.errorMessage.set('Aceite o consentimento LGPD antes de avaliar sinais de triagem.');
      return;
    }

    this.isEvaluating.set(true);
    this.errorMessage.set(null);

    try {
      const payload = buildTriagePresetPayload(preset);
      const response = await this.triageService.evaluate(this.apiBaseUrl(), {
        consentAccepted: true,
        consentVersion: 'lgpd-v1',
        ...payload,
      });

      this.disclaimerText.set(response.disclaimer || DEFAULT_TRIAGE_DISCLAIMER);
      this.evaluation.set({
        region: response.region,
        painScore: response.painScore,
        shouldAlert: response.shouldAlert,
        requiresHumanConfirmation: response.requiresHumanConfirmation,
        disclaimer: response.disclaimer || DEFAULT_TRIAGE_DISCLAIMER,
        suggestedPrompt: response.suggestedPrompt ?? null,
      });
      this.humanConfirmed.set(false);
    } catch (err: unknown) {
      this.errorMessage.set(err instanceof Error ? err.message : String(err));
    } finally {
      this.isEvaluating.set(false);
    }
  }

  confirmWithPatient(): void {
    if (!this.evaluation()) {
      return;
    }
    this.humanConfirmed.set(true);
  }
}
