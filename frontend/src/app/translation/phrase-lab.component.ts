import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  viewChild,
  inject,
  OnDestroy,
  signal,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import { HolisticCaptureService } from '../vision/holistic-capture.service';
import { guessSign, signFrame, vocabulary } from './isolated-sign';
import { Clip, Examples, features, parsePhrases, suggest } from './phrase-model';

@Component({
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'sb-phrase-lab',
  imports: [RouterLink, WorkspaceHeadingComponent],
  templateUrl: './phrase-lab.component.html',
  styleUrl: './phrase-lab.component.scss',
})
export class PhraseLabComponent implements OnDestroy {
  private readonly preview = viewChild.required<ElementRef<HTMLElement>>('preview');
  readonly camera = inject(HolisticCaptureService).createSession();
  phrases = ['Quero água, por favor', 'Onde fica o banheiro?'];
  editing = false;
  editError = '';
  private readonly history: string[] = [];
  readonly examples: Examples = new Map();
  readonly message = signal('Enquadre as mãos e o tronco. Deixe espaço para mover os braços.');
  readonly busy = signal(false);
  readonly recording = signal(false);
  readonly hands = signal(false);
  readonly vocabulary = vocabulary.join(', ');
  private isolated = false;
  private sequence: (number[] | null)[] = [];
  private clip: Clip = [];
  private timer?: ReturnType<typeof setTimeout>;
  private version = 0;
  private seen = 0;
  private target = '';
  get ready() {
    return this.phrases.every((p) => this.count(p) === 3);
  }
  count(p: string) {
    return this.examples.get(p)?.length ?? 0;
  }

  savePhrases(value: string) {
    if (this.busy() || this.examples.size) return;
    const labels = parsePhrases(value);
    if (typeof labels === 'string') {
      this.editError = labels;
      return;
    }
    this.phrases = labels;
    this.editing = false;
    this.editError = '';
    this.message.set('Lista atualizada. Faça três repetições por frase.');
  }

  undo() {
    if (this.busy()) return;
    const label = this.history.pop();
    if (!label) return;
    const clips = this.examples.get(label);
    if (!clips) return;
    clips.pop();
    if (!clips.length) this.examples.delete(label);
    this.message.set('Última repetição removida — ' + label);
  }

  async open(video: HTMLVideoElement) {
    const version = ++this.version;
    this.busy.set(true);
    this.message.set('Permita o uso da câmera para começar.');
    try {
      const ok = await this.camera.start({
        videoElement: video,
        audio: false,
        sessionId: crypto.randomUUID(),
        getSourceLanguage: () => 'LIBRAS-BR',
        getIsMirrored: () => true,
        onFrame: (payload) => {
          if (version !== this.version) return;
          const vector = features(payload);
          this.hands.set(!!vector);
          if (!this.recording()) return;
          if (this.isolated) {
            if (this.sequence.length < 240) this.sequence.push(signFrame(payload));
            return;
          }
          this.seen++;
          if (vector) this.clip.push(vector);
        },
      });
      if (version !== this.version) return;
      if (!ok) {
        this.close();
        this.message.set(this.camera.workerStatus());
        return;
      }
      this.message.set('Escolha uma frase. A captura começa após dois segundos e dura quatro.');
    } catch {
      if (version === this.version) {
        this.close();
        this.message.set(
          'Não foi possível abrir a câmera. Confira as permissões e tente novamente.',
        );
      }
    } finally {
      if (version === this.version) this.busy.set(false);
    }
  }

  capture(label = '', isolated = false) {
    if (
      this.busy() ||
      !this.camera.workerReady() ||
      !this.hands() ||
      (!isolated && !label && !this.ready) ||
      this.count(label) >= 3
    )
      return;
    this.preview().nativeElement.scrollIntoView({ block: 'center', behavior: 'instant' });
    this.isolated = isolated;
    this.sequence = [];
    this.target = label;
    this.clip = [];
    this.seen = 0;
    this.busy.set(true);
    this.message.set(
      isolated
        ? 'Prepare-se. Em dois segundos, faça um sinal da lista.'
        : 'Prepare-se em 2 segundos. ' + (label || 'Escolha uma das frases.'),
    );
    this.timer = setTimeout(() => {
      this.recording.set(true);
      this.message.set('Sinalize agora. ' + label);
      this.timer = setTimeout(() => this.finish(), 4000);
    }, 2000);
  }
  private finish() {
    this.busy.set(false);
    this.recording.set(false);
    if (this.isolated) {
      const result = guessSign(this.sequence);
      this.sequence = [];
      this.message.set(
        result
          ? 'Sugestão de sinal isolado — ' + result + '. Confira se corresponde ao que você fez.'
          : 'Sinal inconclusivo. Mantenha as mãos visíveis e tente de novo.',
      );
      return;
    }
    const clip = this.clip;
    this.clip = [];
    if (clip.length < 8 || clip.length < this.seen * 0.6) {
      this.message.set('Perdi as mãos durante a captura. Ajuste o enquadramento e repita.');
      return;
    }
    if (!clip.some((row) => row.some((v, i) => Math.abs(v - clip[0][i]) > 0.12))) {
      this.message.set('Quase não houve movimento. Sinalize a frase inteira e tente de novo.');
      return;
    }
    if (!this.target) {
      const result = suggest(this.examples, clip);
      this.message.set(
        result
          ? 'Sugestão experimental — ' + result
          : 'Não consegui distinguir as frases. Repita o teste.',
      );
      return;
    }
    const list = this.examples.get(this.target) ?? [];
    this.history.push(this.target);
    this.examples.set(this.target, [...list, clip]);
    this.message.set(
      this.ready
        ? 'Treino concluído. Teste uma das frases sem indicar qual.'
        : 'Exemplo registrado. ' + this.target + ' (' + this.count(this.target) + ' de 3).',
    );
  }
  close() {
    ++this.version;
    clearTimeout(this.timer);
    this.clip = [];
    this.sequence = [];
    this.camera.stop(true);
    this.busy.set(false);
    this.recording.set(false);
    this.hands.set(false);
    this.message.set('Câmera desligada. Os exemplos continuam nesta tela.');
  }
  reset() {
    this.close();
    this.examples.clear();
    this.history.length = 0;
    this.message.set('Exemplos apagados e câmera desligada.');
  }
  ngOnDestroy() {
    this.reset();
  }
}
