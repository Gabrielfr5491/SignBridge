import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
  OnChanges,
  OnDestroy,
  SimpleChanges,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import { parsePhrases } from '../translation/phrase-model';
import { TurnDetector, atRest } from './turn-detector';
import { PersonalModel, phraseFrame } from './personal-model';

@Component({
  selector: 'sb-phrase-reader',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './phrase-reader.html',
  styleUrl: './phrase-reader.scss',
})
export class PhraseReaderComponent implements OnChanges, OnDestroy {
  readonly bank = input.required<string[]>();
  readonly paired = input.required<boolean>();
  readonly blocked = input.required<boolean>();
  readonly occupied = input.required<boolean>();
  readonly selected = output<string>();
  readonly cameraChange = output<boolean>();
  readonly open = signal(false);
  readonly labels = signal<string[]>([]);
  readonly draft = signal('');
  readonly candidate = signal('');
  readonly active = signal(false);
  readonly message = signal('');
  readonly progress = signal(0);
  readonly capture = inject(HolisticCaptureService).createSession();
  readonly preview = viewChild.required<ElementRef<HTMLVideoElement>>('preview');
  readonly turns = new TurnDetector();
  model?: PersonalModel;
  private token = 0;
  private timer?: number;
  ngOnChanges(changes: SimpleChanges) {
    if (changes['bank']) {
      this.reset();
      this.labels.set(this.bank().slice(0, 2));
    }
    if (changes['paired'] || this.blocked()) {
      this.candidate.set('');
      this.turns.reset();
    }
    if (this.occupied()) this.stop();
  }
  toggle(label: string) {
    this.labels.update((rows) =>
      rows.includes(label) ? rows.filter((x) => x !== label) : [...rows, label],
    );
    this.message.set('');
  }
  add() {
    if (!this.labels().length && /[\p{L}\p{N}]/u.test(this.draft())) {
      this.labels.set([this.draft().trim().normalize('NFC')]);
      this.draft.set('');
      this.message.set('');
      return;
    }
    const check = parsePhrases([...this.labels(), this.draft()].join('\n'));
    if (typeof check === 'string' || check.length !== this.labels().length + 1) {
      this.message.set(typeof check === 'string' ? check : 'Digite uma frase por vez.');
      return;
    }
    this.labels.set(check);
    this.draft.set('');
    this.message.set('');
  }
  async start() {
    if (this.active() || this.occupied() || document.hidden || this.labels().length < 2) return;
    const id = ++this.token;
    this.model ??= new PersonalModel(this.labels());
    this.active.set(true);
    this.cameraChange.emit(true);
    this.message.set('Aguardando a câmera e o leitor de movimentos…');
    try {
      const video = this.preview().nativeElement;
      const ok = await this.capture.start({
        videoElement: video,
        audio: false,
        sessionId: 'personal',
        getSourceLanguage: () => 'LIBRAS-BR',
        getIsMirrored: () => false,
        onFrame: (frame, time) => {
          if (id !== this.token || !this.model) return;
          if (this.candidate() || this.blocked()) {
            this.turns.reset();
            return;
          }
          if (frame.poseWorldLandmarks.length !== 99) {
            this.turns.reset();
            this.message.set('Enquadre o tronco e os braços.');
            return;
          }
          const resting = atRest(frame);
          const row = resting ? null : phraseFrame(frame);
          if (!resting && !row) {
            this.turns.reset();
            this.message.set('Não consegui localizar as mãos. Repita a frase.');
            return;
          }
          const stage = this.turns.stage;
          const clip = this.turns.push(row, time);
          if (!clip) {
            if (stage !== this.turns.stage)
              this.message.set(
                this.turns.stage === 'ready'
                  ? 'Pode sinalizar agora.'
                  : this.turns.stage === 'signing'
                    ? 'Lendo a frase. Baixe as mãos ao terminar.'
                    : 'Baixe as mãos.',
              );
            return;
          }
          if (clip === 'retry') {
            this.message.set('Use de 1 a 10 segundos por frase. Repita.');
            return;
          }
          const result = this.model.read(clip);
          this.progress.set(this.model.step);
          this.message.set(result.error ?? result.progress ?? 'Confira a sugestão.');
          if (result.phrase) this.candidate.set(result.phrase);
        },
      });
      if (id !== this.token) return;
      if (!ok) throw new Error();
      (video.srcObject as MediaStream | null)?.getVideoTracks()[0]?.addEventListener(
        'ended',
        () => {
          if (id === this.token) this.stop();
        },
        { once: true },
      );
      this.message.set('Baixe as mãos para começar.');
      this.timer = window.setInterval(() => {
        if (this.capture.workerStatus().startsWith('Erro')) {
          this.stop();
          this.message.set('Leitor indisponível. Tente novamente ou digite a mensagem.');
        }
      }, 1000);
    } catch {
      if (id === this.token) {
        this.stop();
        this.message.set('Não foi possível abrir a câmera. Confira a permissão.');
      }
    }
  }
  dismiss() {
    this.turns.reset();
    this.candidate.set('');
    this.message.set('Baixe as mãos para continuar.');
  }
  accept() {
    if (this.candidate() && this.paired() && !this.blocked()) {
      this.selected.emit(this.candidate());
      this.dismiss();
    }
  }
  @HostListener('document:visibilitychange')
  hidden() {
    if (document.hidden) this.stop();
  }
  stop() {
    this.token++;
    clearInterval(this.timer);
    this.capture.stop();
    this.turns.reset();
    if (this.active()) this.cameraChange.emit(false);
    this.active.set(false);
    this.candidate.set('');
    this.message.set('');
  }
  reset() {
    this.stop();
    this.model = undefined;
    this.progress.set(0);
    this.draft.set('');
  }
  ngOnDestroy() {
    this.reset();
  }
}
