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
import { TeachSignsComponent } from '../recording/teach-signs';
import { Teaching } from '../recording/teaching.service';
import {
  CameraRecognitionStatusUpdate,
  ReadSign,
  SignHubService,
  SignRun,
  SignSuggestion,
} from '../transport/sign-hub.service';
import {
  GlossToSentenceToken,
  Via1SourceSignLocale,
  Via1TargetSpokenLanguage,
} from './gloss-to-sentence.contracts';
import { GlossToSentenceService } from './gloss-to-sentence.service';
import { SERVICE_PHRASE_GROUPS } from './libras-demo-catalog';
import { ReadSignsComponent } from './read-signs.component';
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
  imports: [ReadSignsComponent, TeachSignsComponent],
  templateUrl: './via1-panel.component.html',
  styleUrl: './via1-panel.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class Via1PanelComponent {
  private readonly glossToSentence = inject(GlossToSentenceService);
  private readonly signHub = inject(SignHubService);
  readonly speechSynthesis = inject(SpeechSynthesisService);
  readonly teaching = inject(Teaching);

  readonly apiBaseUrl = input.required<string>();
  readonly liveUpdate = input<UnifiedTranslationResult | null>(null);
  readonly isRealCapture = input(false);
  readonly startInConversation = input(false);
  readonly cameraStatus = input<CameraRecognitionStatusUpdate | null>(null);
  readonly recognizerStatus = input<CameraRecognitionStatusUpdate | null>(null);

  readonly requestCameraFocus = output<void>();
  readonly subtitleEmitted = output<string>();
  readonly sourceLocaleChanged = output<Via1SourceSignLocale>();
  readonly targetLanguageChanged = output<Via1TargetSpokenLanguage>();
  readonly presetTriggered = output<readonly GlossToSentenceToken[]>();
  readonly signReplyRequested = output<string>();
  readonly recognitionTurnEnded = output<void>();

  readonly sourceLocale = signal<Via1SourceSignLocale>('LIBRAS-BR');
  readonly targetLanguage = signal<Via1TargetSpokenLanguage>('pt-BR');
  readonly provisionalGloss = signal('Aguardando sinal');
  readonly refinedSentence = signal('Nenhuma sugestão ainda.');
  readonly draftSentence = signal('');
  readonly directionalVector = signal('NONE');
  readonly engine = signal('Aguardando reconhecimento');
  readonly stageStatus = signal('Aguardando entrada');
  readonly recognitionState = signal<
    | 'IDLE'
    | 'DETECTING_SIGN'
    | 'HANDS_OUT_OF_FRAME'
    | 'UNRECOGNIZED_SIGN'
    | 'PARTIAL_RESULT'
    | 'RECOGNIZED'
  >('IDLE');
  readonly lowConfidenceWarning = signal(false);
  readonly errorMessage = signal<string | null>(null);
  /** Signs read one by one in this message. A doubt only becomes part of it when the person answers. */
  private readonly signRuns = signal<readonly SignRun[]>([]);
  readonly readSigns = computed(() => this.signRuns().flatMap((run) => run.signs));
  readonly unanswered = computed(() => this.readSigns().filter((sign) => !sign.chosen).length);
  private readonly answered = new Set<number>();
  readonly confirmedMessages = signal<readonly ConfirmedVia1Message[]>([]);
  /** Ordem de leitura da conversa: do turno mais antigo ao mais recente. */
  readonly thread = computed(() => [...this.confirmedMessages()].reverse());
  readonly presets = PRESET_SCENARIOS;

  readonly origin = signal<'manual' | 'simulação' | 'câmera'>('manual');
  readonly previewOrigin = signal<'simulação' | 'câmera' | null>(null);
  readonly personalPreview = signal(false);
  readonly confirmationStatus = signal('');
  readonly canConfirm = computed(
    () => !!this.draftSentence().trim() && this.pendingSegments().length === 0,
  );
  readonly conversationMode = signal(false);
  readonly conversationTurn = signal<1 | 2>(1);
  readonly pendingSegments = signal<
    readonly { key: string; text: string; replacesDraft?: boolean }[]
  >([]);
  readonly collectedSegments = signal(0);
  readonly segmentNotice = signal('');
  private readonly reviewTokens = signal<readonly (GlossToSentenceToken | null)[]>([]);
  readonly sentenceSuggestion = signal<string | null>(null);
  readonly reviewBusy = signal(false);
  private reviewGeneration = 0;
  readonly canReviewWhole = computed(
    () =>
      this.conversationMode() &&
      this.origin() === 'câmera' &&
      this.reviewTokens().length >= 2 &&
      this.reviewTokens().every((token) => token !== null) &&
      !this.pendingSegments().length,
  );

  private invalidateSentenceReview(): void {
    this.reviewGeneration++;
    this.sentenceSuggestion.set(null);
    this.reviewBusy.set(false);
  }

  async reviewWholeSentence(): Promise<void> {
    if (!this.canReviewWhole() || this.reviewBusy()) return;
    const tokens = this.reviewTokens().filter(
      (token): token is GlossToSentenceToken => token !== null,
    );
    const version = ++this.reviewGeneration;
    this.reviewBusy.set(true);
    this.sentenceSuggestion.set(null);
    try {
      const result = await this.glossToSentence.synthesize(this.apiBaseUrl(), {
        tokens,
        sourceSignLocale: this.sourceLocale(),
        targetLanguage: this.targetLanguage(),
      });
      if (version !== this.reviewGeneration) return;
      if (
        result.requiresReview === true ||
        !result.sentence?.trim() ||
        result.sentence.trim().length > 1200 ||
        result.targetLanguage !== this.targetLanguage() ||
        result.sourceSignLocale !== this.sourceLocale()
      ) {
        this.segmentNotice.set('Não foi possível refinar com segurança. Seu rascunho foi mantido.');
        return;
      }
      this.sentenceSuggestion.set(result.sentence.trim());
      this.segmentNotice.set(
        'Sugestão de frase inteira disponível. Verifique se preserva o significado.',
      );
    } catch {
      if (version === this.reviewGeneration)
        this.segmentNotice.set('Não foi possível refinar. Seu rascunho foi mantido.');
    } finally {
      if (version === this.reviewGeneration) this.reviewBusy.set(false);
    }
  }

  useWholeSentenceSuggestion(): void {
    const suggestion = this.sentenceSuggestion();
    if (!suggestion || !this.canReviewWhole()) return;
    this.useQuickMessage(suggestion);
    this.segmentNotice.set(
      'Sugestão aplicada ao rascunho. Confirme somente se o significado estiver correto.',
    );
  }
  private readonly seenFinals = new Set<string>();
  private readonly latestFinalSequence = new Map<string, number>();
  private readonly draftWindows = new Map<
    string,
    { text: string; token: GlossToSentenceToken | null }
  >();
  private readonly uncertainWindows = new Set<string>();

  private resetDraftWindows(): void {
    this.draftWindows.clear();
    this.uncertainWindows.clear();
    this.latestFinalSequence.clear();
  }

  // The real backend emits a cumulative sentence snapshot, not an independent
  // fragment. Sequence IDs count signs, and tokenCount restarts for each window.
  private windowKey(update: UnifiedTranslationResult, finalKey: string): string {
    if (
      Number.isSafeInteger(update.sequenceId) &&
      Number.isSafeInteger(update.tokenCount) &&
      update.tokenCount! >= 1 &&
      update.sequenceId! >= update.tokenCount!
    )
      return `${update.sessionId}:window:${update.sequenceId! - update.tokenCount! + 1}`;
    return finalKey;
  }

  private setAutomaticWindow(
    windowKey: string,
    text: string,
    token: GlossToSentenceToken | null,
  ): boolean {
    const windows = new Map(this.draftWindows);
    windows.set(windowKey, { text, token });
    const draft = [...windows.values()]
      .map((window) => window.text)
      .filter(Boolean)
      .join(' ');
    if (draft.length > 1200) return false;
    this.invalidateSentenceReview();
    this.draftWindows.set(windowKey, { text, token });
    this.draftSentence.set(draft);
    this.reviewTokens.set([...windows.values()].map((window) => window.token));
    this.collectedSegments.set(windows.size);
    this.confirmationStatus.set('');
    return true;
  }

  toggleConversation(): void {
    if (this.pendingSegments().length) {
      this.segmentNotice.set('Revise ou descarte os trechos pendentes antes de sair deste modo.');
      return;
    }
    this.invalidateSentenceReview();
    this.reviewTokens.set([]);
    this.resetDraftWindows();
    this.recognitionTurnEnded.emit();
    this.conversationMode.update((current) => !current);
    if (this.conversationMode() && this.draftSentence().trim()) this.manualDraft = true;
    this.pendingSegments.set([]);
    this.collectedSegments.set(0);
    this.segmentNotice.set('');
  }

  private appendSegment(text: string): boolean {
    const draft = [this.draftSentence().trim(), text.trim()].filter(Boolean).join(' ');
    if (draft.length > 1200) {
      this.segmentNotice.set(
        'A mensagem ficou longa. Confirme ou corrija antes de adicionar outro trecho.',
      );
      return false;
    }
    this.invalidateSentenceReview();
    this.draftSentence.set(draft);
    this.collectedSegments.update((count) => count + 1);
    this.confirmationStatus.set('');
    return true;
  }

  addPendingSegment(key: string): void {
    const item = this.pendingSegments().find((entry) => entry.key === key);
    if (!item) return;
    if (item.replacesDraft) {
      this.useQuickMessage(item.text);
    } else if (!this.appendSegment(item.text)) return;
    // Remember accepted windows even in manual mode. Later cumulative updates
    // of that same window must never be appended a second time.
    this.draftWindows.set(key, { text: item.text, token: null });
    this.reviewTokens.set([]);
    this.manualDraft = true;
    this.origin.set('manual');
    this.pendingSegments.update((current) => current.filter((entry) => entry.key !== key));
    this.segmentNotice.set('Rascunho atualizado. Revise o texto completo.');
  }

  discardPendingSegment(key: string): void {
    this.pendingSegments.update((current) => current.filter((entry) => entry.key !== key));
  }

  clearConversationDraft(): void {
    this.closeSigns();
    this.invalidateSentenceReview();
    this.reviewTokens.set([]);
    this.draftSentence.set('');
    this.resetDraftWindows();
    if (this.isRealCapture()) this.clearRecognitionPreview();
    this.recognitionTurnEnded.emit();
    this.pendingSegments.set([]);
    this.collectedSegments.set(0);
    this.manualDraft = false;
    this.draftReplacementId = null;
    this.origin.set('manual');
    this.segmentNotice.set('Rascunho limpo. A câmera não foi desligada.');
  }

  clearConversation(): void {
    this.clearConversationDraft();
    this.confirmedMessages.set([]);
    void this.signHub.forgetSigns();
    this.teaching.stop();
    this.conversationTurn.set(1);
    this.confirmationStatus.set('Conversa apagada deste dispositivo.');
  }

  // Explicit re-arm when the signer wants a fresh recognition window. Do not
  // erase reviewed or unconfirmed text, pending segments, or conversation history.
  beginNextSign(): void {
    if (!this.isRealCapture()) return;
    this.closeSigns();
    this.invalidateSentenceReview();
    this.clearRecognitionPreview();
    this.recognitionTurnEnded.emit();
    this.segmentNotice.set('Pronto para outro sinal. O rascunho foi mantido.');
  }

  private clearRecognitionPreview(): void {
    this.recognitionState.set('IDLE');
    this.stageStatus.set('Aguardando outro sinal');
    this.provisionalGloss.set('Aguardando sinal');
    this.refinedSentence.set('Aguardando outro sinal.');
    this.directionalVector.set('NONE');
    this.previewOrigin.set(null);
    this.personalPreview.set(false);
    this.lowConfidenceWarning.set(false);
  }

  /** The camera read more signs, or the server decided some of them again after an answer. */
  private takeRun(run: SignRun): void {
    this.teaching.hold(run.signs);
    this.signRuns.update((runs) =>
      runs.some((known) => known.id === run.id)
        ? runs.map((known) => (known.id === run.id ? run : known))
        : [...runs, run],
    );
    if (this.manualDraft || this.draftReplacementId !== null) {
      this.offerAutomaticSigns(run);
    } else if (this.setAutomaticWindow(`signs:${run.id}`, run.text, null)) {
      this.origin.set('câmera');
    } else {
      this.confirmationStatus.set('A mensagem ficou longa. Confirme antes de continuar.');
    }
  }

  /** The person is writing, so what the camera is sure of waits beside the text instead of changing it. */
  private offerAutomaticSigns(run: SignRun): void {
    for (const sign of run.signs) {
      if (!sign.automatic || !sign.chosen || this.answered.has(sign.id)) continue;
      this.answered.add(sign.id);
      const entry = { key: `sign:${sign.id}`, text: sign.chosen.text };
      this.pendingSegments.update((pending) => [...pending, entry].slice(-10));
    }
  }

  async chooseSign(sign: ReadSign, option: SignSuggestion): Promise<void> {
    const run = this.signRuns().find((known) => known.signs.some((other) => other.id === sign.id));
    if (!run) return;
    // A spelled word has no sign to learn, and an earlier answer about it was wrong.
    if (option.spelled) this.teaching.unteach(sign);
    else this.teaching.teach(sign, option);
    // The answer shows at once; the sentence follows when the server puts the signs together.
    const answer = { ...sign, chosen: option, automatic: false };
    const signs = run.signs.map((other) => (other.id === sign.id ? answer : other));
    this.signRuns.update((runs) =>
      runs.map((known) => (known === run ? { ...run, signs } : known)),
    );
    this.confirmationStatus.set(`“${option.text}” foi para a sua mensagem.`);
    this.choiceStatus()?.nativeElement.focus({ preventScroll: true });
    if (this.manualDraft || this.draftReplacementId !== null) {
      this.answered.add(sign.id);
      this.pendingSegments.update((all) => all.filter((entry) => entry.key !== `sign:${sign.id}`));
      this.appendSegment(this.asContinuation(option));
    }
    const updated = await (option.spelled
      ? this.signHub.chooseWord(sign.id, option.text, this.targetLanguage())
      : this.signHub.chooseSign(sign.id, option.gloss, this.targetLanguage()));
    if (!this.signRuns().some((known) => known.id === run.id)) return;
    this.takeRun(updated ?? { ...run, signs, text: this.joined(signs) });
  }

  async removeSign(sign: ReadSign): Promise<void> {
    const run = this.signRuns().find((known) => known.signs.some((other) => other.id === sign.id));
    if (!run) return;
    this.teaching.unteach(sign);
    const signs = run.signs.filter((other) => other.id !== sign.id);
    this.confirmationStatus.set('Sinal retirado. Repita ou digite a mensagem.');
    this.choiceStatus()?.nativeElement.focus({ preventScroll: true });
    const updated = await this.signHub.removeSign(sign.id, this.targetLanguage());
    if (!this.signRuns().some((known) => known.id === run.id)) return;
    this.takeRun(updated ?? { ...run, signs, text: this.joined(signs) });
  }

  /** Only for when the server is away: the words side by side, "Quero" and "Banco" as "Quero banco". */
  private joined(signs: readonly ReadSign[]): string {
    return signs
      .flatMap((sign) => (sign.chosen ? [sign.chosen] : []))
      .map((chosen, index) => (index ? this.insideSentence(chosen) : chosen.text))
      .join(' ');
  }

  private asContinuation(option: SignSuggestion): string {
    const draft = this.draftSentence().trim();
    return draft !== '' && !/[.!?…]$/.test(draft) ? this.insideSentence(option) : option.text;
  }

  /** "Banco" is written with a capital letter only on its button. Names and "CPF" always are. */
  private insideSentence({ text, spelled }: SignSuggestion): string {
    return this.targetLanguage() !== 'pt-BR' || spelled || /^\p{Lu}{2}/u.test(text)
      ? text
      : text.charAt(0).toLocaleLowerCase('pt-BR') + text.slice(1);
  }

  private closeSigns(): void {
    this.signRuns.set([]);
    this.answered.clear();
    this.teaching.release();
  }

  useCurrentCameraSuggestion(): void {
    if (
      this.conversationMode() ||
      this.previewOrigin() !== 'câmera' ||
      this.recognitionState() !== 'RECOGNIZED' ||
      this.lowConfidenceWarning()
    )
      return;
    this.manualDraft = false;
    this.origin.set('câmera');
    this.draftSentence.set(this.refinedSentence());
    this.confirmationStatus.set('');
  }

  private handleLiveTranslation(update: UnifiedTranslationResult): void {
    const key = `${update.sessionId}:${update.sequenceId ?? `${update.timestampMs}:${update.provisionalGloss}`}`;
    if (this.seenFinals.has(key)) return;
    if (Number.isSafeInteger(update.sequenceId)) {
      const latest = this.latestFinalSequence.get(update.sessionId);
      if (latest !== undefined && update.sequenceId! <= latest) return;
    }
    this.demoRequest++;
    this.provisionalGloss.set(update.provisionalGloss);
    this.directionalVector.set(update.directionalVector ?? 'NONE');
    this.lowConfidenceWarning.set(Boolean(update.isLowConfidence));
    this.previewOrigin.set('câmera');
    const personal = update.recognitionSource === 'personal-local';
    this.personalPreview.set(personal);
    if (!update.isFinal) {
      this.recognitionState.set('PARTIAL_RESULT');
      this.stageStatus.set('Resultado parcial');
      this.refinedSentence.set('Refinando frase...');
      this.subtitleEmitted.emit(`Via 1 (glosa): ${update.provisionalGloss}`);
      return;
    }
    // The server may send the same final result more than once. A provisional
    // update is never added to the draft, and repeated real signs can have a new key.
    if (Number.isSafeInteger(update.sequenceId)) {
      this.latestFinalSequence.set(update.sessionId, update.sequenceId!);
      if (this.latestFinalSequence.size > 16)
        this.latestFinalSequence.delete(this.latestFinalSequence.keys().next().value!);
    }
    this.seenFinals.add(key);
    const windowKey = this.windowKey(update, key);
    this.invalidateSentenceReview();
    if (this.seenFinals.size > 256) this.seenFinals.delete(this.seenFinals.values().next().value!);
    const text = update.refinedSentence?.trim();
    if (
      !text ||
      update.isLowConfidence ||
      (!personal && (!Number.isFinite(update.confidence) || update.confidence < 0.65)) ||
      (this.conversationMode() && this.uncertainWindows.has(windowKey))
    ) {
      if (this.conversationMode()) this.uncertainWindows.add(windowKey);
      this.recognitionState.set('PARTIAL_RESULT');
      this.stageStatus.set('Trecho não incluído');
      this.lowConfidenceWarning.set(true);
      this.refinedSentence.set('Não foi possível reconhecer com segurança. Repita ou digite.');
      this.segmentNotice.set('Trecho incerto não adicionado à mensagem.');
      return;
    }
    this.recognitionState.set('RECOGNIZED');
    this.stageStatus.set('Pronta para revisão');
    this.engine.set(personal ? 'PERSONAL_LOCAL' : 'SIGNALR_PIPELINE');
    this.refinedSentence.set(text);
    if (this.conversationMode() || this.readSigns().length) {
      const single =
        update.tokenCount === 1 ||
        (update.tokenCount === undefined && !/\s/.test(update.provisionalGloss.trim()));
      const token =
        !personal &&
        single &&
        /^[A-Z][A-Z0-9_]+$/.test(update.conceptId) &&
        update.provisionalGloss.trim()
          ? {
              conceptId: update.conceptId,
              gloss: update.provisionalGloss,
              directionalVector: update.directionalVector ?? 'NONE',
              facialExpressionHint: null,
            }
          : null;
      const existed = this.draftWindows.has(windowKey);
      if (
        this.manualDraft ||
        this.draftReplacementId !== null ||
        !this.setAutomaticWindow(windowKey, text, token)
      ) {
        const pending = this.pendingSegments();
        if (pending.length >= 10 && !pending.some((entry) => entry.key === windowKey)) {
          this.segmentNotice.set(
            'Fila de revisão cheia. Repita o novo trecho após revisar os anteriores.',
          );
          return;
        }
        const entry = { key: windowKey, text, replacesDraft: existed };
        this.pendingSegments.set(
          pending.some((item) => item.key === windowKey)
            ? pending.map((item) => (item.key === windowKey ? entry : item))
            : [...pending, entry],
        );
        this.segmentNotice.set('Novo trecho aguardando revisão, sem alterar sua edição.');
      } else {
        this.origin.set('câmera');
        this.segmentNotice.set(
          existed
            ? 'Frase atualizada com os sinais reconhecidos. Continue sinalizando.'
            : 'Trecho adicionado ao rascunho. Continue sinalizando.',
        );
      }
      // Only confirmed messages are announced as the actual conversational text.
      return;
    }
    this.offerDraft(text, 'câmera');
    // Signs read after it join this sentence.
    this.draftWindows.clear();
    this.draftWindows.set(windowKey, { text, token: null });
    this.subtitleEmitted.emit(
      `Via 1 (${update.targetLanguage === 'en-US' ? 'en-US' : 'pt-BR'}): ${text}`,
    );
  }
  readonly presentation = signal<string | null>(null);
  readonly largerPresentation = signal(false);
  readonly copyingStatus = signal('');
  private readonly deafPersonPhrases = [
    { label: 'Na faculdade', phrases: ['Você pode me dizer onde fica a secretaria?'] },
    { label: 'No atendimento', phrases: ['Prefiro conversar por texto.'] },
    { label: 'No transporte', phrases: ['Pode escrever aqui, por favor?'] },
    { label: 'Em qualquer lugar', phrases: ['Pode repetir?'] },
  ];
  readonly quickPhraseGroups = computed(() =>
    this.conversationTurn() === 2 ? SERVICE_PHRASE_GROUPS : this.deafPersonPhrases,
  );
  readonly turnNames = { 1: 'Pessoa que usa Libras', 2: 'Quem atende' } as const;

  passTurn(): void {
    this.conversationTurn.update((turn) => (turn === 1 ? 2 : 1));
  }

  private readonly choiceStatus = viewChild<ElementRef<HTMLElement>>('choiceStatus');
  private readonly draftField = viewChild<ElementRef<HTMLTextAreaElement>>('conversationDraft');
  private readonly messageDialog = viewChild<ElementRef<HTMLDialogElement>>('messageDialog');
  private returnFocus: HTMLElement | null = null;
  private draftReplacementId: number | null = null;

  focusDraft(): void {
    this.draftField()?.nativeElement.focus();
  }

  useQuickMessage(text: string): void {
    this.invalidateSentenceReview();
    this.reviewTokens.set([]);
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

  /** It was no sentence that the site knows, but every sign of it has an answer. */
  readonly signsRead = computed(
    () =>
      this.recognitionState() === 'UNRECOGNIZED_SIGN' &&
      !!this.cameraStatus()?.run &&
      !this.unanswered(),
  );
  readonly recognitionStateLabel = computed(() => {
    switch (this.recognitionState()) {
      case 'DETECTING_SIGN':
        return 'Detectando novo sinal';
      case 'HANDS_OUT_OF_FRAME':
        return 'Mãos fora do quadro';
      case 'UNRECOGNIZED_SIGN':
        if (this.signsRead()) return 'Sinais lidos';
        return this.unanswered() ? 'Qual sinal foi?' : 'Não reconheci este sinal';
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
      this.demoRequest++;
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
    effect(() => {
      const camStatus = this.cameraStatus();
      if (!camStatus) {
        return;
      }

      // Waiting for the next sign must not hide a suggestion the person is still reading.
      const isReading = untracked(this.recognitionState) === 'RECOGNIZED';
      if (camStatus.state === 'AWAITING_SIGN' && isReading) {
        return;
      }

      if (camStatus.state === 'DETECTING_SIGN' || camStatus.state === 'AWAITING_SIGN') {
        this.clearRecognitionPreview();
        if (camStatus.state === 'DETECTING_SIGN') {
          this.recognitionState.set('DETECTING_SIGN');
          this.stageStatus.set('Detectando novo sinal');
        }
      } else if (
        camStatus.state === 'HANDS_OUT_OF_FRAME' ||
        camStatus.state === 'UNRECOGNIZED_SIGN'
      ) {
        this.clearRecognitionPreview();
        this.recognitionState.set(camStatus.state);
        this.stageStatus.set(camStatus.message);
      } else if (camStatus.state === 'PARTIAL_RESULT') {
        this.recognitionState.set('PARTIAL_RESULT');
        this.lowConfidenceWarning.set(true);
      }
      // A backend recognition event alone is not a reviewed final sentence.
    });

    effect(() => {
      const status = this.recognizerStatus();
      if (status?.run) untracked(() => this.takeRun(status.run!));
    });
    effect(() => {
      if (!this.isRealCapture()) untracked(() => this.closeSigns());
    });

    effect(() => this.teaching.turn.set(this.conversationTurn()));

    effect(() => {
      if (this.startInConversation()) untracked(() => this.conversationMode.set(true));
    });
    effect(() => {
      const update = this.liveUpdate();
      if (update) untracked(() => this.handleLiveTranslation(update));
    });
  }

  onSourceLocaleChange(event: Event): void {
    this.invalidateSentenceReview();
    this.reviewTokens.set([]);
    if (this.conversationMode() && this.draftSentence().trim()) this.manualDraft = true;
    const select = event.target as HTMLSelectElement;
    const next: Via1SourceSignLocale = select.value === 'ASL-US' ? 'ASL-US' : 'LIBRAS-BR';
    this.demoRequest++;
    this.sourceLocale.set(next);
    this.sourceLocaleChanged.emit(next);
  }

  onTargetLanguageChange(event: Event): void {
    this.invalidateSentenceReview();
    this.reviewTokens.set([]);
    if (this.conversationMode() && this.draftSentence().trim()) this.manualDraft = true;
    const select = event.target as HTMLSelectElement;
    const next: Via1TargetSpokenLanguage = select.value === 'en-US' ? 'en-US' : 'pt-BR';
    this.demoRequest++;
    this.targetLanguage.set(next);
    this.targetLanguageChanged.emit(next);
  }

  onDraftInput(event: Event): void {
    this.invalidateSentenceReview();
    this.reviewTokens.set([]);
    const input = event.target as HTMLTextAreaElement;
    this.manualDraft = true;
    this.origin.set('manual');
    this.draftSentence.set(input.value);
    this.confirmationStatus.set('');
  }

  confirmDraft(speakAfterConfirm: boolean): void {
    const text = this.draftSentence().trim();
    if (!text || this.pendingSegments().length) {
      return;
    }

    const lang = this.targetLanguage();
    this.closeSigns();
    this.invalidateSentenceReview();
    this.reviewTokens.set([]);
    this.draftSentence.set('');
    this.resetDraftWindows();
    if (this.isRealCapture()) this.clearRecognitionPreview();
    this.recognitionTurnEnded.emit();
    this.manualDraft = false;
    this.collectedSegments.set(0);
    this.pendingSegments.set([]);
    this.segmentNotice.set('');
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
      return [{ id: ++this.messageSeq, text, language: lang, spoken, turn }, ...current];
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
      if (response.requiresReview || !response.sentence?.trim()) {
        this.refinedSentence.set('A frase precisa de revisão. Nenhum significado foi presumido.');
        this.stageStatus.set('Simulação: revisão necessária');
        this.recognitionState.set('PARTIAL_RESULT');
        this.lowConfidenceWarning.set(true);
        return;
      }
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
