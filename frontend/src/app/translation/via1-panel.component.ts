import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  inject,
  input,
  output,
  signal,
} from '@angular/core';
import { UnifiedTranslationResult } from '../contracts/holistic.contracts';
import { CameraRecognitionStatusUpdate } from '../transport/sign-hub.service';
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
  localPtBr: string;
  localEnUs: string;
  tokens: readonly GlossToSentenceToken[];
}

export interface ConfirmedVia1Message {
  id: number;
  text: string;
  language: Via1TargetSpokenLanguage;
  spoken: boolean;
}

const PRESET_SCENARIOS: readonly Via1PresetScenario[] = [
  {
    id: 'help-1s2s',
    testId: 'via1-demo-help-1s2s',
    label: 'AJUDAR (Eu → Você)',
    provisionalGloss: 'AJUDAR',
    directionalVector: '1S_TO_2S',
    localPtBr: 'Eu te ajudo.',
    localEnUs: 'I help you.',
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
    localPtBr: 'Você me ajuda.',
    localEnUs: 'You help me.',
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
    localPtBr: 'Eu quero água.',
    localEnUs: 'I want water.',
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
    localPtBr: 'Estou com dor de cabeça.',
    localEnUs: 'I have a headache.',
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
  readonly cameraStatus = input<CameraRecognitionStatusUpdate | null>(null);

  readonly subtitleEmitted = output<string>();
  readonly sourceLocaleChanged = output<Via1SourceSignLocale>();
  readonly targetLanguageChanged = output<Via1TargetSpokenLanguage>();
  readonly presetTriggered = output<readonly GlossToSentenceToken[]>();

  readonly sourceLocale = signal<Via1SourceSignLocale>('LIBRAS-BR');
  readonly targetLanguage = signal<Via1TargetSpokenLanguage>('pt-BR');
  readonly provisionalGloss = signal('Aguardando sinal');
  readonly refinedSentence = signal('Aguardando refinamento');
  readonly draftSentence = signal('');
  readonly directionalVector = signal('NONE');
  readonly engine = signal('Aguardando reconhecimento');
  readonly stageStatus = signal('Inativo');
  readonly recognitionState = signal<
    'IDLE' | 'HANDS_OUT_OF_FRAME' | 'UNRECOGNIZED_SIGN' | 'PARTIAL_RESULT' | 'RECOGNIZED'
  >('IDLE');
  readonly lowConfidenceWarning = signal(false);
  readonly errorMessage = signal<string | null>(null);
  readonly confirmedMessages = signal<readonly ConfirmedVia1Message[]>([]);
  readonly presets = PRESET_SCENARIOS;

  private messageSeq = 0;

  readonly recognitionStateLabel = computed(() => {
    switch (this.recognitionState()) {
      case 'HANDS_OUT_OF_FRAME':
        return 'Mãos fora do quadro';
      case 'UNRECOGNIZED_SIGN':
        return 'Não reconheci este sinal';
      case 'PARTIAL_RESULT':
        return 'Resultado parcial';
      case 'RECOGNIZED':
        return 'Sinal reconhecido';
      default:
        return 'Aguardando sinal';
    }
  });

  constructor() {
    effect(() => {
      const camStatus = this.cameraStatus();
      if (!camStatus) {
        return;
      }

      if (camStatus.state === 'HANDS_OUT_OF_FRAME') {
        this.recognitionState.set('HANDS_OUT_OF_FRAME');
        this.stageStatus.set('Mãos fora do quadro');
      } else if (camStatus.state === 'UNRECOGNIZED_SIGN') {
        this.recognitionState.set('UNRECOGNIZED_SIGN');
        this.stageStatus.set('Não reconheci este sinal');
      } else if (camStatus.state === 'PARTIAL_RESULT') {
        this.recognitionState.set('PARTIAL_RESULT');
        this.lowConfidenceWarning.set(true);
      } else if (camStatus.state === 'RECOGNIZED') {
        this.recognitionState.set('RECOGNIZED');
        this.lowConfidenceWarning.set(false);
      }
    });

    effect(() => {
      const update = this.liveUpdate();
      if (!update) {
        return;
      }

      this.provisionalGloss.set(update.provisionalGloss);
      this.directionalVector.set(update.directionalVector ?? 'NONE');
      this.lowConfidenceWarning.set(Boolean(update.isLowConfidence));

      if (!update.isFinal) {
        this.recognitionState.set('PARTIAL_RESULT');
        this.stageStatus.set('Resultado parcial');
        this.refinedSentence.set('Refinando frase...');
        this.subtitleEmitted.emit(`Via 1 (glosa): ${update.provisionalGloss}`);
        return;
      }

      if (update.refinedSentence) {
        this.recognitionState.set(update.isLowConfidence ? 'PARTIAL_RESULT' : 'RECOGNIZED');
        this.stageStatus.set(update.isLowConfidence ? 'Resultado parcial' : 'Final (SignalR)');
        this.refinedSentence.set(update.refinedSentence);
        this.draftSentence.set(update.refinedSentence);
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

  onDraftInput(event: Event): void {
    const input = event.target as HTMLInputElement;
    this.draftSentence.set(input.value);
  }

  onToggleSpeech(): void {
    this.speechSynthesis.toggleEnabled();
  }

  confirmDraft(speakAfterConfirm: boolean): void {
    const text = this.draftSentence().trim() || this.refinedSentence().trim();
    if (!text || text === 'Aguardando refinamento' || text === 'Refinando frase...') {
      return;
    }

    const lang = this.targetLanguage();
    this.refinedSentence.set(text);
    this.subtitleEmitted.emit(text);
    const spoken = speakAfterConfirm ? this.speechSynthesis.speakNow(text, lang) : false;

    this.confirmedMessages.update((current) => [
      {
        id: ++this.messageSeq,
        text,
        language: lang,
        spoken,
      },
      ...current.slice(0, 4),
    ]);
  }

  simulateCameraState(state: 'HANDS_OUT_OF_FRAME' | 'UNRECOGNIZED_SIGN' | 'PARTIAL_RESULT'): void {
    this.recognitionState.set(state);
    if (state === 'HANDS_OUT_OF_FRAME') {
      this.stageStatus.set('Mãos fora do quadro');
      this.lowConfidenceWarning.set(false);
      this.subtitleEmitted.emit('Mãos fora do quadro. Enquadre tronco, mãos e rosto.');
    } else if (state === 'UNRECOGNIZED_SIGN') {
      this.stageStatus.set('Não reconheci este sinal');
      this.lowConfidenceWarning.set(false);
      this.subtitleEmitted.emit('Não reconheci este sinal. Tente repetir mais devagar.');
    } else {
      this.stageStatus.set('Resultado parcial');
      this.lowConfidenceWarning.set(true);
      this.provisionalGloss.set('QUERER');
      this.draftSentence.set('Eu quero água.');
      this.refinedSentence.set('Eu quero água.');
      this.subtitleEmitted.emit('Resultado parcial — confira o rascunho antes de confirmar.');
    }
  }

  async runPreset(scenario: Via1PresetScenario): Promise<void> {
    this.errorMessage.set(null);
    this.provisionalGloss.set(scenario.provisionalGloss);
    this.directionalVector.set(scenario.directionalVector);
    this.recognitionState.set('PARTIAL_RESULT');
    this.stageStatus.set('Resultado parcial');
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
      this.draftSentence.set(response.sentence);
      this.engine.set(response.cacheHit ? `${response.engine} (cache)` : response.engine);
      this.recognitionState.set('RECOGNIZED');
      this.stageStatus.set('Final');
      this.subtitleEmitted.emit(`Via 1 (${response.targetLanguage}): ${response.sentence}`);
      this.speechSynthesis.speak(response.sentence, this.targetLanguage());
    } catch (err: unknown) {
      const reason = err instanceof Error ? err.message : String(err);
      if (!reason.includes('(HTTP ')) {
        const lang = this.targetLanguage();
        const fallbackSentence = lang === 'en-US' ? scenario.localEnUs : scenario.localPtBr;
        this.refinedSentence.set(fallbackSentence);
        this.draftSentence.set(fallbackSentence);
        this.engine.set('LOCAL_PRESET_DEMO');
        this.recognitionState.set('RECOGNIZED');
        this.stageStatus.set('Demonstração local');
        this.subtitleEmitted.emit(`Via 1 (${lang}): ${fallbackSentence}`);
        this.speechSynthesis.speak(fallbackSentence, lang);
        return;
      }
      this.errorMessage.set(reason);
      this.stageStatus.set('Erro');
    }
  }
}
