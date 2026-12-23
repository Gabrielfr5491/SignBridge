import {
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  OnDestroy,
  OnInit,
  signal,
  viewChild,
} from '@angular/core';
import { Cloud } from '../account/cloud';
import { HolisticFramePayload } from '../contracts/holistic.contracts';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import {
  MAX_CONVERSATION_MS,
  MAX_MS,
  MotionFrame,
  pack,
  TakeProblem,
  TakeRecorder,
  TakeResult,
  toFrame,
} from './motion';
import { exampleTake } from './example-take';
import { MotionFigureComponent } from './motion-figure';
import { SignDemoComponent } from './sign-demo';

/** Change it whenever the consent text changes: every contributor is stored with the text they accepted. */
export const CONSENT_VERSION = '2026-12-23';
export const PHRASES_PER_ROUND = 8;
const codeKey = 'signbridge.recorder.v1';
const codePattern = /^[0-9a-f]{8}(-[0-9a-f]{4}){3}-[0-9a-f]{12}$/;

interface Phrase {
  id: string;
  text: string;
  subject: string;
  /** Name of the avatar sign, when the item is one sign and not a sentence. */
  sign: string | null;
  takes: number;
  mine: number;
}
interface Progress {
  recorded: number;
  remaining: number;
  phrases: Phrase[];
}
type Job =
  | { op: 'save'; arg: { id: string; phrase: string; data: string } }
  | { op: 'undo'; arg: { id: string } };
type Phase = 'idle' | 'countdown' | 'signing' | 'saved' | 'problem' | 'complete';

const problems: Record<TakeProblem, string> = {
  still: 'Não vi suas mãos se mexerem. Levante as mãos e sinalize depois da contagem.',
  short: 'Foi muito rápido. Sinalize a frase inteira e depois abaixe as mãos.',
  hands: 'Perdi suas mãos. Afaste-se um pouco para elas aparecerem o tempo todo.',
  slow: 'Este aparelho está lento para gravar. Feche outros programas ou use outro aparelho.',
  body: 'Não vejo seu corpo. Fique de frente, com os ombros aparecendo.',
  long: 'Não vi o fim da frase. Abaixe as mãos quando terminar.',
};

function storedCode(): string | null {
  try {
    const code = localStorage.getItem(codeKey);
    return code && codePattern.test(code) ? code : null;
  } catch {
    return null;
  }
}
function storeCode(code: string | null) {
  try {
    if (code) localStorage.setItem(codeKey, code);
    else localStorage.removeItem(codeKey);
  } catch {
    /* The code still works while the page is open, and the page shows it. */
  }
}

@Component({
  selector: 'sb-record-page',
  imports: [WorkspaceHeadingComponent, MotionFigureComponent, SignDemoComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './record-page.html',
  styleUrl: './record-page.scss',
  host: { '(window:beforeunload)': 'warnUnsent($event)' },
})
export class RecordPageComponent implements OnInit, OnDestroy {
  readonly cloud = inject(Cloud);
  readonly camera = inject(HolisticCaptureService).createSession();
  private readonly video = viewChild<ElementRef<HTMLVideoElement>>('video');
  private readonly title = viewChild<ElementRef<HTMLElement>>('title');

  readonly example = exampleTake();
  readonly takes = computed(() => Array.from({ length: this.phrase()?.takes ?? 0 }, (_, i) => i));
  readonly states = [
    'AC AL AM AP BA CE DF ES GO MA MG MS MT PA PB PE PI PR RJ RN RO RR RS SC SE SP TO',
  ].flatMap((list) => list.split(' '));

  readonly step = signal<'start' | 'camera' | 'record' | 'done' | 'deleted'>('start');
  readonly code = signal(storedCode());
  readonly recorded = signal(0);
  readonly busy = signal(false);
  readonly note = signal('');
  readonly copied = signal(false);
  readonly confirming = signal(false);

  readonly round = signal<Phrase[]>([]);
  readonly remaining = signal(0);
  readonly hasMore = computed(
    () =>
      this.remaining() > this.round().length ||
      this.round().some((phrase) => phrase.mine < phrase.takes),
  );
  readonly index = signal(0);
  readonly phrase = computed(() => this.round().at(this.index()));
  readonly isConversation = computed(() => this.phrase()?.subject === 'Conversa');
  readonly phase = signal<Phase>('idle');
  readonly count = signal(0);
  readonly running = computed(() => !['idle', 'complete'].includes(this.phase()));

  readonly frame = signal<MotionFrame | null>(null);
  readonly lastTake = signal<MotionFrame[] | null>(null);
  readonly bodySeen = signal(false);
  readonly handSeen = signal(false);
  /** The device is still reading images from more than a second ago. */
  readonly late = signal(false);
  /** The avatar is showing how to do the sign. */
  readonly showingSign = signal(false);

  readonly jobs = signal<Job[]>([]);
  readonly sendFailed = signal(false);
  private sending = false;

  private recorder: TakeRecorder | null = null;
  /** When the person said that the take is over. */
  private endedAt = Infinity;
  private history: string[] = [];
  private misses = 0;
  private readonly skipped = new Set<string>();
  private timer?: ReturnType<typeof setTimeout>;

  ngOnInit() {
    if (this.code() && this.cloud.configured) void this.resume(this.code() ?? '', false);
  }
  ngOnDestroy() {
    clearTimeout(this.timer);
    this.camera.stop(true);
  }

  warnUnsent(event: Event) {
    if (this.jobs().length) event.preventDefault();
  }

  async join(form: HTMLFormElement) {
    const values = new FormData(form);
    await this.run(async () => {
      const code = await this.cloud.record<string>('join', null, {
        consent: values.has('consent'),
        adult: values.has('adult'),
        version: CONSENT_VERSION,
        use: values.get('use'),
        hand: values.get('hand'),
        region: values.get('region'),
      });
      this.code.set(code);
      storeCode(code);
      await this.loadRound();
      await this.openCamera();
    });
  }

  /** Reads the progress of a code typed by the person or kept on this device. */
  async resume(typed: string, open = true) {
    const code = typed.trim().toLowerCase();
    if (!codePattern.test(code)) {
      this.note.set('Confira o código. Ele tem 36 letras, números e traços.');
      return;
    }
    await this.run(async () => {
      try {
        this.code.set(code);
        await this.loadRound();
        storeCode(code);
      } catch (error) {
        this.code.set(null);
        if (!isStatus(error, 404)) {
          this.code.set(storedCode());
          throw error;
        }
        if (storedCode() === code) storeCode(null);
        if (open) this.note.set('Não encontramos gravações com esse código.');
        return;
      }
      if (open) await this.openCamera();
    });
  }

  async start() {
    await this.run(() => this.openCamera());
  }

  async nextRound() {
    await this.run(async () => {
      await this.loadRound();
      await this.openCamera();
    });
  }

  private async loadRound() {
    // A phrase skipped today only returns after all the others.
    const progress = await this.cloud.record<Progress>('next', this.code(), {
      limit: PHRASES_PER_ROUND,
      skip: [...this.skipped],
    });
    this.recorded.set(progress.recorded);
    this.remaining.set(progress.remaining);
    this.round.set(progress.phrases);
    this.index.set(0);
    this.resetPhrase();
  }

  private async openCamera() {
    if (!this.round().length) {
      this.show('done');
      return;
    }
    this.bodySeen.set(false);
    this.handSeen.set(false);
    this.frame.set(null);
    this.show('camera');
    // The stage only exists after the step above is rendered.
    await new Promise((resolve) => setTimeout(resolve));
    const ok = await this.camera.start({
      videoElement: this.video()?.nativeElement,
      sessionId: crypto.randomUUID(),
      getSourceLanguage: () => 'LIBRAS-BR',
      getIsMirrored: () => true,
      captureMode: () =>
        this.showingSign() ? 'paused' : this.phase() === 'signing' ? 'every' : 'live',
      onFrame: (payload, takenAt) => this.receive(payload, takenAt),
    });
    if (!ok) {
      this.show('start');
      this.note.set(this.camera.workerStatus());
    }
  }

  private receive(payload: HolisticFramePayload, takenAt: number) {
    const frame = toFrame(payload, takenAt);
    this.late.set(this.camera.delayMs() > 1200);
    this.frame.set(frame);
    if (frame) this.bodySeen.set(true);
    if (frame?.left.length || frame?.right.length) this.handSeen.set(true);
    const result = this.recorder?.push(payload, takenAt);
    if (result) this.finishTake(result);
    else if (this.recorder && takenAt >= this.endedAt) this.finishTake(this.recorder.finish());
  }

  ready() {
    this.resetPhrase();
    this.show('record');
  }

  record(seconds = 3) {
    clearTimeout(this.timer);
    this.showingSign.set(false);
    this.recorder = null;
    this.note.set('');
    this.phase.set('countdown');
    this.count.set(seconds);
    const tick = () => {
      this.count.update((value) => value - 1);
      if (this.count() > 0) {
        this.timer = setTimeout(tick, 1000);
        return;
      }
      this.phase.set('signing');
      this.endedAt = Infinity;
      this.recorder = new TakeRecorder(this.isConversation() ? MAX_CONVERSATION_MS : MAX_MS);
    };
    this.timer = setTimeout(tick, 1000);
  }

  /** A slow device may still have to read the last images, so the take ends when they arrive. */
  endTake() {
    this.endedAt = performance.now();
  }

  private finishTake(result: TakeResult) {
    this.recorder = null;
    if ('problem' in result) {
      this.note.set(problems[result.problem]);
      if (++this.misses >= 2) {
        this.pause();
        return;
      }
      this.phase.set('problem');
      this.timer = setTimeout(() => this.record(), 3500);
      return;
    }
    const phrase = this.phrase();
    if (!phrase) return;
    this.misses = 0;
    const id = crypto.randomUUID();
    this.history.push(id);
    this.lastTake.set(result.frames);
    this.enqueue({ op: 'save', arg: { id, phrase: phrase.id, data: pack(result.frames) } });
    this.setMine(phrase.mine + 1);
    this.recorded.update((value) => value + 1);
    if (phrase.mine + 1 >= phrase.takes) {
      this.phase.set('complete');
      return;
    }
    this.phase.set('saved');
    this.timer = setTimeout(() => this.record(2), 1200);
  }

  pause() {
    clearTimeout(this.timer);
    this.recorder = null;
    this.misses = 0;
    this.phase.set('idle');
  }

  undo() {
    const id = this.history.pop();
    const phrase = this.phrase();
    if (!id || !phrase) return;
    this.pause();
    this.lastTake.set(null);
    this.setMine(phrase.mine - 1);
    this.recorded.update((value) => value - 1);
    // The first job may already have arrived, even without an answer, so it is undone on the server.
    const waiting = this.jobs().findIndex((job, i) => i > 0 && job.arg.id === id);
    if (waiting >= 0) this.jobs.update((jobs) => jobs.filter((_, i) => i !== waiting));
    else this.enqueue({ op: 'undo', arg: { id } });
    this.note.set('Última gravação apagada.');
  }
  canUndo() {
    return this.history.length > 0;
  }

  nextPhrase() {
    const phrase = this.phrase();
    if (phrase && phrase.mine < phrase.takes) this.skipped.add(phrase.id);
    if (this.index() + 1 >= this.round().length) {
      this.finishRound();
      return;
    }
    this.index.update((value) => value + 1);
    this.resetPhrase();
    this.focusTitle();
  }

  finishRound() {
    this.pause();
    this.camera.stop(true);
    this.show('done');
  }

  private resetPhrase() {
    this.pause();
    this.history = [];
    this.lastTake.set(null);
    this.note.set('');
    this.showingSign.set(this.step() !== 'start' && !!this.phrase()?.sign);
  }
  private setMine(mine: number) {
    this.round.update((round) =>
      round.map((phrase, i) => (i === this.index() ? { ...phrase, mine } : phrase)),
    );
  }

  private enqueue(job: Job) {
    this.jobs.update((jobs) => [...jobs, job]);
    void this.send();
  }

  async send() {
    if (this.sending) return;
    this.sending = true;
    this.sendFailed.set(false);
    try {
      for (let job = this.jobs().at(0); job; job = this.jobs().at(0)) {
        try {
          await this.cloud.record(job.op, this.code(), job.arg);
        } catch (error) {
          const full = isStatus(error, 507);
          if (full || isStatus(error, 404)) {
            this.jobs.set([]);
            this.finishRound();
            this.note.set(
              full
                ? 'O espaço para gravações acabou por agora. As últimas não foram guardadas. Obrigado pela ajuda!'
                : 'Este código foi apagado, então as últimas gravações não foram guardadas.',
            );
            return;
          }
          // Refused for good, so sending again would only block the next ones.
          // 409 means that there are already enough takes, for example from another tab.
          if (![400, 409, 413].some((status) => isStatus(error, status))) throw error;
        }
        this.jobs.update((jobs) => jobs.slice(1));
      }
    } catch {
      this.sendFailed.set(true);
    } finally {
      this.sending = false;
    }
  }

  async copyCode() {
    try {
      await navigator.clipboard.writeText(this.code() ?? '');
      this.copied.set(true);
    } catch {
      this.note.set('Não foi possível copiar. Selecione o código e copie.');
    }
  }

  /** Lets another person record on the same device, so two people are never counted as one. */
  forget() {
    storeCode(null);
    this.code.set(null);
    this.recorded.set(0);
    this.confirming.set(false);
    this.copied.set(false);
    this.camera.stop(true);
    this.note.set('');
    this.show('start');
  }

  async leave() {
    await this.run(async () => {
      this.pause();
      this.camera.stop(true);
      this.jobs.set([]);
      try {
        await this.cloud.record('leave', this.code());
      } catch (error) {
        if (!isStatus(error, 404)) throw error;
      }
      this.forget();
      this.show('deleted');
    });
  }

  private show(step: ReturnType<typeof this.step>) {
    this.step.set(step);
    this.focusTitle();
  }
  private focusTitle() {
    setTimeout(() => {
      const title = this.title()?.nativeElement;
      title?.focus({ preventScroll: true });
      title?.scrollIntoView?.({ block: 'nearest' });
    });
  }

  private async run(work: () => Promise<void>) {
    if (this.busy()) return;
    this.busy.set(true);
    this.note.set('');
    try {
      await work();
    } catch (error) {
      this.note.set(
        isStatus(error, 429)
          ? 'Muitas pessoas estão entrando agora. Tente de novo em alguns minutos.'
          : 'Não foi possível falar com o serviço. Confira sua internet e tente de novo.',
      );
    } finally {
      this.busy.set(false);
    }
  }
}

function isStatus(error: unknown, status: number): boolean {
  return error instanceof Error && error.message === String(status);
}
