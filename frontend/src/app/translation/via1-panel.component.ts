import {
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  effect,
  inject,
  input,
  output,
  signal,
  untracked,
  viewChild,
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
  edited?: boolean;
  turn?: 1 | 2;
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
  readonly isRealCapture = input(false);
  readonly cameraStatus = input<CameraRecognitionStatusUpdate | null>(null);

  readonly requestCameraFocus = output<void>();
  readonly subtitleEmitted = output<string>();
  readonly sourceLocaleChanged = output<Via1SourceSignLocale>();
  readonly targetLanguageChanged = output<Via1TargetSpokenLanguage>();
  readonly presetTriggered = output<readonly GlossToSentenceToken[]>();

  readonly sourceLocale = signal<Via1SourceSignLocale>('LIBRAS-BR');
  readonly targetLanguage = signal<Via1TargetSpokenLanguage>('pt-BR');
  readonly provisionalGloss = signal('Aguardando sinal');
  readonly refinedSentence = signal('Nenhuma sugestão ainda.');
  readonly draftSentence = signal('');
  readonly directionalVector = signal('NONE');
  readonly engine = signal('Aguardando reconhecimento');
  readonly stageStatus = signal('Aguardando entrada');
  readonly recognitionState = signal<
    'IDLE' | 'HANDS_OUT_OF_FRAME' | 'UNRECOGNIZED_SIGN' | 'PARTIAL_RESULT' | 'RECOGNIZED'
  >('IDLE');
  readonly lowConfidenceWarning = signal(false);
  readonly retryRequested = signal(false);
  readonly recognitionHelp = computed(() => {
    if (!this.isRealCapture()) return '';
    if (this.retryRequested()) return 'Câmera ativa. Sinalize novamente quando estiver pronto.';
    return this.recognitionState() === 'UNRECOGNIZED_SIGN'
      ? 'Não consegui reconhecer. Tente o sinal novamente ou digite a mensagem.'
      : '';
  });
  readonly errorMessage = signal<string | null>(null);
  readonly confirmedMessages = signal<readonly ConfirmedVia1Message[]>([]);
  readonly presets = PRESET_SCENARIOS;

  readonly origin = signal<'manual' | 'simulação' | 'câmera'>('manual');
  readonly previewOrigin = signal<'simulação' | 'câmera' | null>(null);
  readonly confirmationStatus = signal('');
  readonly canConfirm = computed(() => !!this.draftSentence().trim());
  readonly conversationMode = signal(false);
  readonly conversationTurn = signal<1 | 2>(1);
  readonly presentation = signal<string | null>(null);
  readonly largerPresentation = signal(false);
  readonly copyingStatus = signal('');
  readonly quickMessages = [
    { place: 'Na faculdade', text: 'Você pode me dizer onde fica a secretaria?' },
    { place: 'No atendimento', text: 'Prefiro conversar por texto.' },
    { place: 'No transporte', text: 'Pode escrever aqui, por favor?' },
    { place: 'Em qualquer lugar', text: 'Pode repetir?' },
  ] as const;
  private readonly draftField = viewChild<ElementRef<HTMLTextAreaElement>>('conversationDraft');
  private readonly messageDialog = viewChild<ElementRef<HTMLDialogElement>>('messageDialog');
  private returnFocus: HTMLElement | null = null;
  private draftReplacementId: number | null = null;

  focusDraft(): void {
    this.draftField()?.nativeElement.focus();
  }

  retryRecognition(): void {
    this.clearCameraSuggestion();
    this.stageStatus.set('Aguardando sinal');
    this.recognitionState.set('IDLE');
    this.retryRequested.set(true);
  }

  private clearCameraSuggestion(): void {
    this.previewOrigin.set(null);
    this.refinedSentence.set('Nenhuma sugestão ainda.');
    this.provisionalGloss.set('Aguardando sinal');
    this.directionalVector.set('NONE');
    this.lowConfidenceWarning.set(false);
    if (!this.manualDraft && this.origin() === 'câmera') {
      this.origin.set('manual');
      this.draftSentence.set('');
    }
  }

  private markUnrecognized(): void {
    this.clearCameraSuggestion();
    this.retryRequested.set(false);
    this.stageStatus.set('Aguardando sinal');
    this.recognitionState.set('UNRECOGNIZED_SIGN');
  }

  useQuickMessage(text: string): void {
    this.manualDraft = true;
    this.origin.set('manual');
    this.draftSentence.set(text);
    this.confirmationStatus.set('');
  }

  editConfirmed(message: ConfirmedVia1Message): void {
    this.draftReplacementId = message.id;
    this.useQuickMessage(message.text);
  }

  presentMessage(text: string, event: Event): void {
    this.returnFocus = event.currentTarget as HTMLElement;
    this.presentation.set(text);
    this.messageDialog()?.nativeElement.showModal();
  }

  closePresentation(): void {
    this.presentation.set(null);
    this.largerPresentation.set(false);
    this.returnFocus?.focus();
    this.returnFocus = null;
  }

  async copyMessage(text: string): Promise<void> {
    try {
      await navigator.clipboard.writeText(text);
      this.copyingStatus.set('Mensagem copiada.');
    } catch {
      this.copyingStatus.set('Não foi possível copiar. Selecione o texto manualmente.');
    }
  }

  private messageSeq = 0;
  private demoRequest = 0;
  private manualDraft = false;

  private offerDraft(text: string, origin: 'simulação' | 'câmera'): void {
    this.previewOrigin.set(origin);
    this.refinedSentence.set(text);
    if (!this.manualDraft) {
      this.draftSentence.set(text);
      this.origin.set(origin);
    }
  }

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
      if (!this.isRealCapture()) return;
      untracked(() => {
        this.demoRequest++;
        this.retryRequested.set(false);
        if (this.recognitionState() === 'UNRECOGNIZED_SIGN') this.recognitionState.set('IDLE');
        if (this.origin() === 'simulação' && !this.manualDraft) {
          this.draftSentence.set('');
          this.refinedSentence.set('Aguardando reconhecimento');
          this.previewOrigin.set(null);
          this.origin.set('manual');
          this.recognitionState.set('IDLE');
          this.lowConfidenceWarning.set(false);
          this.stageStatus.set('Câmera ativa');
          this.provisionalGloss.set('Aguardando sinal');
          this.directionalVector.set('NONE');
        }
      });
    });
    effect(() => {
      const camStatus = this.cameraStatus();
      if (!camStatus) {
        return;
      }

      if (camStatus.state === 'UNRECOGNIZED_SIGN' && this.isRealCapture()) {
        untracked(() => this.markUnrecognized());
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

      this.demoRequest++;
      if (update.isLowConfidence || (update.isFinal && !update.refinedSentence?.trim())) {
        untracked(() => this.markUnrecognized());
        return;
      }
      this.retryRequested.set(false);
      this.provisionalGloss.set(update.provisionalGloss);
      this.directionalVector.set(update.directionalVector ?? 'NONE');
      this.lowConfidenceWarning.set(Boolean(update.isLowConfidence));

      if (!update.isFinal) {
        this.previewOrigin.set('câmera');
        this.recognitionState.set('PARTIAL_RESULT');
        this.stageStatus.set('Resultado parcial');
        this.refinedSentence.set('Refinando frase...');
        this.subtitleEmitted.emit(`Via 1 (glosa): ${update.provisionalGloss}`);
        return;
      }

      if (update.refinedSentence) {
        this.recognitionState.set(update.isLowConfidence ? 'PARTIAL_RESULT' : 'RECOGNIZED');
        this.stageStatus.set(update.isLowConfidence ? 'Resultado parcial' : 'Pronta para revisão');
        this.offerDraft(update.refinedSentence, 'câmera');
        this.engine.set('SIGNALR_PIPELINE');
        const lang: Via1TargetSpokenLanguage =
          update.targetLanguage === 'en-US' ? 'en-US' : 'pt-BR';
        this.subtitleEmitted.emit(`Via 1 (${lang}): ${update.refinedSentence}`);
      }
    });
  }

  onSourceLocaleChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const next: Via1SourceSignLocale = select.value === 'ASL-US' ? 'ASL-US' : 'LIBRAS-BR';
    this.demoRequest++;
    this.sourceLocale.set(next);
    this.sourceLocaleChanged.emit(next);
  }

  onTargetLanguageChange(event: Event): void {
    const select = event.target as HTMLSelectElement;
    const next: Via1TargetSpokenLanguage = select.value === 'en-US' ? 'en-US' : 'pt-BR';
    this.demoRequest++;
    this.targetLanguage.set(next);
    this.targetLanguageChanged.emit(next);
  }

  onDraftInput(event: Event): void {
    const input = event.target as HTMLTextAreaElement;
    this.manualDraft = true;
    this.origin.set('manual');
    this.draftSentence.set(input.value);
    this.confirmationStatus.set('');
  }

  confirmDraft(speakAfterConfirm: boolean): void {
    const text = this.draftSentence().trim();
    if (!text) {
      return;
    }

    const lang = this.targetLanguage();
    this.draftSentence.set('');
    this.manualDraft = false;
    this.subtitleEmitted.emit(text);
    const spoken = speakAfterConfirm ? this.speechSynthesis.speakNow(text, lang) : false;
    this.confirmationStatus.set(
      speakAfterConfirm && !spoken
        ? 'Mensagem confirmada. O áudio não foi reproduzido.'
        : 'Mensagem confirmada.',
    );

    const replacing = this.draftReplacementId;
    this.draftReplacementId = null;
    this.confirmedMessages.update((current) => {
      if (replacing !== null && current.some((message) => message.id === replacing)) {
        return current.map((message) =>
          message.id === replacing
            ? { ...message, text, language: lang, spoken, edited: true }
            : message,
        );
      }
      const turn = this.conversationMode() ? this.conversationTurn() : undefined;
      if (turn) this.conversationTurn.set(turn === 1 ? 2 : 1);
      return [
        { id: ++this.messageSeq, text, language: lang, spoken, turn },
        ...current.slice(0, 4),
      ];
    });
  }

  simulateCameraState(state: 'HANDS_OUT_OF_FRAME' | 'UNRECOGNIZED_SIGN' | 'PARTIAL_RESULT'): void {
    if (this.isRealCapture()) return;
    this.demoRequest++;
    this.previewOrigin.set('simulação');
    this.refinedSentence.set('Nenhum texto neste exemplo');
    if (!this.manualDraft) {
      this.draftSentence.set('');
      this.origin.set('simulação');
    }
    this.recognitionState.set(state);
    if (state === 'HANDS_OUT_OF_FRAME') {
      this.stageStatus.set(
        'Simulação: mãos fora do quadro. Mantenha rosto, tronco e mãos visíveis.',
      );
      this.lowConfidenceWarning.set(false);
      this.subtitleEmitted.emit('Mãos fora do quadro. Enquadre tronco, mãos e rosto.');
    } else if (state === 'UNRECOGNIZED_SIGN') {
      this.stageStatus.set('Simulação: sinal não reconhecido. Repita mais devagar.');
      this.lowConfidenceWarning.set(false);
      this.subtitleEmitted.emit('Não reconheci este sinal. Tente repetir mais devagar.');
    } else {
      this.stageStatus.set('Simulação: resultado parcial. Revise antes de confirmar.');
      this.lowConfidenceWarning.set(true);
      this.provisionalGloss.set('QUERER');
      this.offerDraft('Eu quero água.', 'simulação');
      this.subtitleEmitted.emit('Resultado parcial — confira o rascunho antes de confirmar.');
    }
  }

  async runPreset(scenario: Via1PresetScenario): Promise<void> {
    if (this.isRealCapture()) return;
    const request = ++this.demoRequest;
    this.errorMessage.set(null);
    if (!this.manualDraft) {
      this.draftSentence.set('');
      this.origin.set('simulação');
    }
    this.provisionalGloss.set(scenario.provisionalGloss);
    this.directionalVector.set(scenario.directionalVector);
    this.recognitionState.set('PARTIAL_RESULT');
    this.stageStatus.set('Simulação: preparando exemplo');
    this.previewOrigin.set('simulação');
    this.refinedSentence.set('Refinando frase...');
    this.subtitleEmitted.emit(`Via 1 (provisório): ${scenario.provisionalGloss}`);
    this.presetTriggered.emit(scenario.tokens);

    try {
      const response = await this.glossToSentence.synthesize(this.apiBaseUrl(), {
        tokens: scenario.tokens,
        sourceSignLocale: this.sourceLocale(),
        targetLanguage: this.targetLanguage(),
      });

      if (request !== this.demoRequest) return;
      this.offerDraft(response.sentence, 'simulação');
      this.engine.set(response.cacheHit ? `${response.engine} (cache)` : response.engine);
      this.recognitionState.set('RECOGNIZED');
      this.stageStatus.set('Simulação: exemplo pronto');
      this.subtitleEmitted.emit(`Via 1 (${response.targetLanguage}): ${response.sentence}`);
    } catch (err: unknown) {
      if (request !== this.demoRequest) return;
      const reason = err instanceof Error ? err.message : String(err);
      if (!reason.includes('(HTTP ')) {
        const lang = this.targetLanguage();
        const fallbackSentence = lang === 'en-US' ? scenario.localEnUs : scenario.localPtBr;
        this.offerDraft(fallbackSentence, 'simulação');
        this.engine.set('LOCAL_PRESET_DEMO');
        this.recognitionState.set('RECOGNIZED');
        this.stageStatus.set('Demonstração local');
        this.subtitleEmitted.emit(`Via 1 (${lang}): ${fallbackSentence}`);
        return;
      }
      this.errorMessage.set('Não foi possível carregar este exemplo. Tente novamente.');
      this.stageStatus.set('Simulação indisponível');
    }
  }
}
