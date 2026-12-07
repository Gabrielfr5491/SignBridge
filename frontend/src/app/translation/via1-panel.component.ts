import {
  ChangeDetectionStrategy,
  Component,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { UnifiedTranslationResult } from '../contracts/holistic.contracts';
import {
  GlossToSentenceToken,
  Via1SourceSignLocale,
  Via1TargetSpokenLanguage,
} from './gloss-to-sentence.contracts';
import { GlossToSentenceService } from './gloss-to-sentence.service';
import { SpeechSynthesisService } from './speech-synthesis.service';

export interface Via1PresetScenario {
  id: 'help-1s2s' | 'help-2s1s' | 'want-water' | 'pain-head';
  testId: string;
  label: string;
  provisionalGloss: string;
  directionalVector: string;
  tokens: readonly GlossToSentenceToken[];
}

const PRESET_SCENARIOS: readonly Via1PresetScenario[] = [
  {
    id: 'help-1s2s',
    testId: 'via1-demo-help-1s2s',
    label: 'AJUDAR (Eu → Você)',
    provisionalGloss: 'AJUDAR',
    directionalVector: '1S_TO_2S',
    tokens: [
      {
        conceptId: 'VERB_HELP',
        gloss: 'AJUDAR',
        directionalVector: '1S_TO_2S',
        facialExpressionHint: 'NEUTRAL',
      },
    ],
  },
  {
    id: 'help-2s1s',
    testId: 'via1-demo-help-2s1s',
    label: 'AJUDAR (Você → Eu)',
    provisionalGloss: 'AJUDAR',
    directionalVector: '2S_TO_1S',
    tokens: [
      {
        conceptId: 'VERB_HELP',
        gloss: 'AJUDAR',
        directionalVector: '2S_TO_1S',
        facialExpressionHint: 'NEUTRAL',
      },
    ],
  },
  {
    id: 'want-water',
    testId: 'via1-demo-want-water',
    label: 'QUERER + ÁGUA',
    provisionalGloss: 'QUERER AGUA',
    directionalVector: 'NONE',
    tokens: [
      {
        conceptId: 'VERB_WANT',
        gloss: 'QUERER',
        directionalVector: 'NONE',
        facialExpressionHint: 'NEUTRAL',
      },
      {
        conceptId: 'NOUN_WATER',
        gloss: 'AGUA',
        directionalVector: 'NONE',
        facialExpressionHint: 'NEUTRAL',
      },
    ],
  },
  {
    id: 'pain-head',
    testId: 'via1-demo-pain-head',
    label: 'DOR + CABEÇA',
    provisionalGloss: 'DOR CABECA',
    directionalVector: 'NONE',
    tokens: [
      {
        conceptId: 'SYMPTOM_PAIN',
        gloss: 'DOR',
        directionalVector: 'NONE',
        facialExpressionHint: 'PAIN_BROW_FURROW',
      },
      {
        conceptId: 'NOUN_HEAD',
        gloss: 'CABECA',
        directionalVector: 'NONE',
        facialExpressionHint: 'PAIN_BROW_FURROW',
      },
    ],
  },
];

@Component({
  selector: 'sb-via1-panel',
  standalone: true,
  templateUrl: './via1-panel.component.html',
  styleUrl: './via1-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Via1PanelComponent {
  private readonly glossToSentence = inject(GlossToSentenceService);
  readonly speechSynthesis = inject(SpeechSynthesisService);

  readonly apiBaseUrl = input.required<string>();
  readonly liveUpdate = input<UnifiedTranslationResult | null>(null);
  readonly subtitleEmitted = output<string>();
  readonly sourceLocaleChanged = output<Via1SourceSignLocale>();
  readonly targetLanguageChanged = output<Via1TargetSpokenLanguage>();
  readonly presetTriggered = output<readonly GlossToSentenceToken[]>();

  readonly sourceLocale = signal<Via1SourceSignLocale>('LIBRAS-BR');
  readonly targetLanguage = signal<Via1TargetSpokenLanguage>('pt-BR');
  readonly provisionalGloss = signal('Aguardando sinal');
  readonly refinedSentence = signal('Aguardando refinamento');
  readonly directionalVector = signal('NONE');
  readonly engine = signal('Aguardando reconhecimento');
  readonly stageStatus = signal('Inativo');
  readonly lowConfidenceWarning = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly presets = PRESET_SCENARIOS;

  constructor() {
    effect(() => {
      const update = this.liveUpdate();
      if (!update) {
        return;
      }

      this.provisionalGloss.set(update.provisionalGloss);
      this.directionalVector.set(update.directionalVector ?? 'NONE');
      this.lowConfidenceWarning.set(Boolean(update.isLowConfidence));

      if (!update.isFinal) {
        this.stageStatus.set('Provisório (SignalR)');
        this.refinedSentence.set('Refinando frase...');
        this.subtitleEmitted.emit(`Via 1 (glosa): ${update.provisionalGloss}`);
        return;
      }

      if (update.refinedSentence) {
        this.stageStatus.set('Final (SignalR)');
        this.refinedSentence.set(update.refinedSentence);
        this.engine.set('SIGNALR_PIPELINE');
        const lang: Via1TargetSpokenLanguage =
          update.targetLanguage === 'en-US' ? 'en-US' : 'pt-BR';
        this.subtitleEmitted.emit(`Via 1 (${lang}): ${update.refinedSentence}`);
        this.speechSynthesis.speak(update.refinedSentence, lang);
      }
    });
  }

  onSourceLocaleChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const next: Via1SourceSignLocale = select.value === 'ASL-US' ? 'ASL-US' : 'LIBRAS-BR';
    this.sourceLocale.set(next);
    this.sourceLocaleChanged.emit(next);
  }

  onTargetLanguageChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const next: Via1TargetSpokenLanguage = select.value === 'en-US' ? 'en-US' : 'pt-BR';
    this.targetLanguage.set(next);
    this.targetLanguageChanged.emit(next);
  }

  onToggleSpeech(): void {
    this.speechSynthesis.toggleEnabled();
  }

  async runPreset(scenario: Via1PresetScenario): Promise<void> {
    this.errorMessage.set(null);
    this.provisionalGloss.set(scenario.provisionalGloss);
    this.directionalVector.set(scenario.directionalVector);
    this.stageStatus.set('Provisório');
    this.refinedSentence.set('Refinando frase...');
    this.subtitleEmitted.emit(`Via 1 (provisório): ${scenario.provisionalGloss}`);
    this.presetTriggered.emit(scenario.tokens);

    try {
      const response = await this.glossToSentence.synthesize(this.apiBaseUrl(), {
        tokens: scenario.tokens,
        sourceSignLocale: this.sourceLocale(),
        targetLanguage: this.targetLanguage(),
      });

      this.refinedSentence.set(response.sentence);
      this.engine.set(response.cacheHit ? `${response.engine} (cache)` : response.engine);
      this.stageStatus.set('Final');
      this.subtitleEmitted.emit(`Via 1 (${response.targetLanguage}): ${response.sentence}`);
      this.speechSynthesis.speak(response.sentence, this.targetLanguage());
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      this.errorMessage.set(reason);
      this.stageStatus.set('Erro');
    }
  }
}
