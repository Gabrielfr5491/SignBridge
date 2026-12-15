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
      @if (!model()) {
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
        @if (model()) {
          @if (!recording()) {
            <button (click)="begin()" [disabled]="!capture.workerReady()">Iniciar pergunta</button>
          } @else {
            <button (click)="review()">Revisar mensagem</button>
          }
        } @else {
          <button (click)="selected.emit('retirar-documento')">Simular sugestão de retirada</button>
          <button class="secondary" (click)="refuse()">Simular dúvida</button>
        }
      }
    }
    <p role="status">{{ notice() }}</p>
    @if (feedback() && feedback() !== 'enquadrar') {
      <sb-clip [src]="clips()[feedback()]" label="Orientação da câmera" />
    }
  </section>`,
  styles: `
    video {
      display: block;
      width: 100%;
      aspect-ratio: 4/3;
      object-fit: contain;
      transform: scaleX(-1);
      border-radius: 16px;
      background: #101831;
      margin: 14px 0;
    }
    button {
      margin: 6px 8px 6px 0;
    }
  `,
})
export class CameraComponent implements OnDestroy {
  readonly clips = input.required<Record<string, string>>();
  readonly model = input.required<Model | null>();
  readonly canAsk = input.required<boolean>();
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
        onFrame: (frame) => {
          if (!this.recording() || id !== this.generation) return;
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
