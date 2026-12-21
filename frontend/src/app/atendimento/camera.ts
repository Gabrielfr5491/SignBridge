import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
  OnDestroy,
  inject,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import {
  features,
  hasMeaningfulMovement,
  suggest as match,
  Examples,
} from '../translation/phrase-model';
import { atRest, TurnDetector } from './turn-detector';
import type { HolisticFramePayload } from '../contracts/holistic.contracts';
import { feature, Model, suggest, vector } from './recognition';
import { IconComponent } from './shared';
import { ClipComponent } from './clip';

@Component({
  selector: 'sb-camera',
  imports: [IconComponent, ClipComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: ` <section aria-label="Sinalização por câmera">
    <h2><sb-icon name="frame" /> Sinalizar</h2>
    @if (!active()) {
      <sb-clip [src]="clips()['privacidade']" label="Privacidade e uso da câmera" />
      <p>
        O navegador processa as imagens da câmera para localizar as mãos e a postura. Imagens e
        pontos corporais não são gravados nem enviados à equipe. Só a opção confirmada sai desta
        tela.
      </p>
      @if (prompts().length) {
        <p>
          Prática local. Ensine as perguntas desta situação três vezes cada. A câmera compara
          movimentos e pode errar. Os exemplos são apagados ao desligar.
        </p>
      } @else if (!model()) {
        <p>
          <strong>Teste de câmera sem reconhecimento.</strong> Você escolhe a sugestão simulada.
          Nenhum gesto é traduzido.
        </p>
      }
      <button class="secondary" (click)="start()">Permitir e ligar câmera</button>
    } @else {
      <strong role="status">{{
        capture.isStreaming() ? 'Câmera ligada' : 'Aguardando permissão'
      }}</strong>
      <sb-clip [src]="clips()['enquadrar']" label="Como enquadrar rosto, tronco e mãos" />
      <p>Enquadre rosto, tronco e mãos. Use iluminação de frente.</p>
    }
    <video
      #preview
      [style.display]="active() ? 'block' : 'none'"
      playsinline
      muted
      autoplay
      aria-label="Sua câmera, visível apenas para você"
    ></video>
    @if (active()) {
      <button class="secondary" (click)="stop()">Desligar câmera</button>
      @if (canAsk() && capture.isStreaming()) {
        <sb-clip [src]="clips()['sinalizar']" label="Como sinalizar" />
        @if (prompts().length || model()) {
          @if (!continuous()) {
            <button [disabled]="!capture.workerReady() || recording()" (click)="toggleContinuous()">
              Iniciar conversa contínua
            </button>
          } @else {
            <p>
              Baixe as mãos por dois segundos entre as perguntas. Confira cada sugestão antes de
              confirmar.
            </p>
            @if (trainingLabel(); as label) {
              <p>
                <strong>Ensine a pergunta {{ trained() + 1 }} de {{ prompts().length }}</strong>
              </p>
              <p>{{ label }}</p>
              <p>Repetição {{ count() + 1 }} de 3</p>
            }
            <button class="secondary" (click)="toggleContinuous()">Pausar conversa</button>
          }
        }
        @if (model() && !continuous()) {
          @if (!recording()) {
            <button (click)="begin()" [disabled]="!capture.workerReady()">Iniciar pergunta</button>
          } @else {
            <button (click)="review()">Revisar mensagem</button>
          }
        } @else if (!model() && !prompts().length) {
          <button (click)="selected.emit('retirar-documento')">Simular sugestão de retirada</button>
          <button class="secondary" (click)="refuse()">Simular dúvida</button>
        }
      }
    }
    @if (continuous() && !canAsk()) {
      <p role="status">Leitura pausada. Confira a mensagem ou aguarde a resposta.</p>
    } @else {
      <p role="status">{{ notice() }}</p>
    }
    @if (feedback() && feedback() !== 'enquadrar') {
      <sb-clip [src]="clips()[feedback()]" label="Orientação da câmera" />
    }
  </section>`,
  styles: `
    video {
      display: block;
      width: 100%;
      max-height: 36vh;
      aspect-ratio: 4/3;
      object-fit: contain;
      transform: scaleX(-1);
      border-radius: 16px;
      background: #101831;
      margin: 14px 0;
    }
    button {
      cursor: pointer;
      min-height: 44px;
      padding: 8px 12px;
      color: var(--ink);
      background: var(--soft);
      border: 1px solid var(--sb-border-strong);
      border-radius: 10px;
      font: inherit;
      margin: 6px 8px 6px 0;
    }
  `,
})
export class CameraComponent implements OnDestroy {
  readonly clips = input.required<Record<string, string>>();
  readonly model = input.required<Model | null>();
  readonly canAsk = input.required<boolean>();
  readonly prompts = input<readonly string[]>([]);
  readonly continuous = signal(false);
  readonly trained = signal(0);
  readonly count = signal(0);
  private readonly turns = new TurnDetector();
  private readonly examples: Examples = new Map();
  trainingLabel() {
    return this.prompts()[this.trained()];
  }
  toggleContinuous() {
    this.clearDraft();
    this.continuous.update((v) => !v);
    if (this.continuous()) this.notice.set('Baixe as mãos para começar.');
  }
  private readTurn(frame: HolisticFramePayload, time: number) {
    if (!this.canAsk()) {
      this.turns.reset();
      return;
    }
    if (frame.poseWorldLandmarks.length !== 99) {
      this.turns.reset();
      this.notice.set('Enquadre o tronco e as mãos novamente.');
      return;
    }
    const local = this.prompts().length > 0;
    const before = this.turns.stage;
    const resting = atRest(frame);
    const row = resting ? null : local ? features(frame) : feature(frame);
    if (!resting && !row) {
      if (this.turns.gap(time)) this.refuse();
      else this.notice.set('Mantenha as mãos no quadro.');
      return;
    }
    const turn = this.turns.push(row, time);
    if (!turn) {
      if (this.turns.stage !== before || !this.notice()) {
        this.notice.set(
          this.turns.stage === 'ready'
            ? 'Pode sinalizar agora.'
            : this.turns.stage === 'signing'
              ? 'Lendo movimentos. Baixe as mãos ao terminar.'
              : 'Baixe as mãos para começar.',
        );
      }
      return;
    }
    this.feedback.set('');
    if (turn === 'retry') {
      this.refuse();
      return;
    }
    if (local) {
      const moving = hasMeaningfulMovement(turn);
      if (!moving) {
        this.refuse();
        return;
      }
      const label = this.trainingLabel();
      if (label) {
        const clips = this.examples.get(label) ?? [];
        clips.push(turn);
        this.examples.set(label, clips);
        this.count.set(clips.length % 3);
        if (clips.length === 3) this.trained.update((v) => v + 1);
        this.notice.set(
          this.trainingLabel()
            ? 'Exemplo registrado. Baixe as mãos antes de continuar.'
            : 'Treino concluído. Agora sinalize uma das perguntas.',
        );
        return;
      }
      const item = match(this.examples, turn);
      if (item) this.selected.emit(item);
      else this.refuse();
      return;
    }
    const model = this.model();
    const item = model ? suggest(vector(turn), model) : null;
    if (item) this.selected.emit(item);
    else this.refuse();
  }
  readonly selected = output<string>();
  readonly active = signal(false);
  readonly recording = signal(false);
  readonly notice = signal('');
  readonly feedback = signal('');
  readonly capture = inject(HolisticCaptureService).createSession();
  private readonly preview = viewChild.required<ElementRef<HTMLVideoElement>>('preview');
  private frames: (number[] | null)[] = [];
  private last = 0;
  private generation = 0;
  private watchdog?: number;
  async start() {
    if (this.active() || document.hidden) return;
    const id = ++this.generation;
    this.active.set(true);
    this.notice.set('');
    this.feedback.set('');
    try {
      const ok = await this.capture.start({
        videoElement: this.preview().nativeElement,
        sessionId: 'local',
        audio: false,
        getSourceLanguage: () => 'LIBRAS-BR',
        getIsMirrored: () => false,
        onFrame: (frame, time) => {
          if (id !== this.generation) return;
          if (this.continuous()) {
            this.readTurn(frame, time);
            return;
          }
          if (!this.recording()) return;
          const f = feature(frame);
          this.last = performance.now();
          if (this.frames.length >= 360) {
            this.refuse();
            return;
          }
          this.frames.push(f);
          this.feedback.set(f ? '' : 'enquadrar');
          this.notice.set(f ? '' : 'Ajuste as mãos no quadro. O rascunho continua disponível.');
        },
      });
      if (id !== this.generation) return;
      if (!ok) {
        this.stop();
        this.notice.set('Câmera indisponível ou bloqueada. Escolha uma opção abaixo.');
        return;
      }
      const video = this.preview().nativeElement;
      const stream = video.srcObject as MediaStream;
      stream?.getVideoTracks()[0]?.addEventListener(
        'ended',
        () => {
          if (id === this.generation) this.stop();
        },
        { once: true },
      );
      this.watchdog = window.setInterval(() => {
        if (!this.capture.workerReady() && this.capture.workerStatus().startsWith('Erro')) {
          this.stop();
          this.notice.set('Leitura indisponível. Continue pelas opções.');
        } else if (this.recording() && performance.now() - this.last > 1500) this.refuse();
      }, 1000);
    } catch {
      if (id === this.generation) {
        this.stop();
        this.notice.set('Não foi possível ligar a câmera. Use as opções.');
      }
    }
  }
  begin() {
    this.frames = [];
    this.last = performance.now();
    this.feedback.set('');
    this.notice.set('Sinalize e toque em Revisar mensagem.');
    this.recording.set(true);
  }
  review() {
    const model = this.model();
    const item =
      model && performance.now() - this.last < 1000 ? suggest(vector(this.frames), model) : null;
    this.clearDraft();
    if (item) this.selected.emit(item);
    else this.refuse();
  }
  clearDraft() {
    this.turns.reset();
    this.recording.set(false);
    this.frames = [];
    this.notice.set('');
    this.feedback.set('');
  }
  refuse() {
    this.clearDraft();
    this.feedback.set('recusa');
    this.notice.set('Não consegui identificar. Tente de novo ou escolha uma opção.');
  }
  @HostListener('document:visibilitychange')
  hidden() {
    if (document.hidden) this.stop();
  }
  stop() {
    this.continuous.set(false);
    this.examples.clear();
    this.trained.set(0);
    this.count.set(0);
    this.generation++;
    clearInterval(this.watchdog);
    this.capture.stop();
    this.clearDraft();
    this.active.set(false);
  }
  ngOnDestroy() {
    this.stop();
  }
}
