import {
  afterNextRender,
  ChangeDetectionStrategy,
  Component,
  inject,
  Injector,
  OnDestroy,
  signal,
  viewChild,
} from '@angular/core';
import { RouterLink } from '@angular/router';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import { AvatarViewerComponent } from '../avatar/avatar-viewer.component';
import { expandPlaybackItemsToQueue, QueuedClipItem } from '../avatar/animation-queue.controller';
import { resolveConfiguredApiBaseUrl } from '../config/api-base-url';
import { findLocalLibrasDemo, LocalLibrasDemoEntry } from '../translation/libras-demo-catalog';
import { TextToSignService } from '../translation/text-to-sign.service';
import { PhraseReaderComponent } from './phrase-reader';
import { IconComponent } from './shared';

interface Exchange {
  question: string;
  answer: string;
  rendering: 'avatar' | 'video';
}

@Component({
  selector: 'sb-solo-conversation',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    RouterLink,
    WorkspaceHeadingComponent,
    PhraseReaderComponent,
    AvatarViewerComponent,
    IconComponent,
  ],
  templateUrl: './solo-conversation.html',
  styleUrl: './solo-conversation.scss',
})
export class SoloConversationComponent implements OnDestroy {
  readonly phrases = ['Preciso de ajuda.', 'Quero água, por favor.'];
  readonly draft = signal('');
  readonly question = signal('');
  readonly reply = signal('');
  readonly completed = signal<Exchange[]>([]);
  readonly busy = signal(false);
  readonly notice = signal('');
  readonly queue = signal<QueuedClipItem[]>([]);
  readonly video = signal<LocalLibrasDemoEntry | null>(null);
  readonly videoEnded = signal(false);
  readonly played = signal(0);
  readonly output = signal('');
  private readonly injector = inject(Injector);
  private readonly translator = inject(TextToSignService);
  private readonly avatar = viewChild(AvatarViewerComponent);
  private readonly reader = viewChild(PhraseReaderComponent);
  private request: AbortController | null = null;

  propose(text: string) {
    if (!this.draft() && !this.question() && this.completed().length < 20) this.draft.set(text);
  }

  confirm() {
    if (!this.draft() || this.question()) return;
    this.question.set(this.draft());
    this.draft.set('');
    this.notice.set('');
  }

  clearOutput() {
    this.avatar()?.stopSequence();
    this.queue.set([]);
    this.video.set(null);
    this.videoEnded.set(false);
    this.played.set(0);
    this.output.set('');
  }

  async translate() {
    const text = this.reply().trim();
    if (!this.question() || !text || this.busy()) return;
    this.clearOutput();
    this.busy.set(true);
    this.notice.set('Preparando os sinais. O serviço pode demorar ao iniciar.');
    const request = new AbortController();
    this.request = request;
    const timeout = setTimeout(() => request.abort(), 65000);
    try {
      const base = resolveConfiguredApiBaseUrl();
      const response = await this.translator.translate(
        base,
        { text, sourceLanguage: 'pt-BR', targetSignLocale: 'LIBRAS-BR' },
        request.signal,
      );
      if (this.request !== request) return;
      if (
        response.coverageStatus !== 'COVERED' ||
        response.ambiguityPrompt ||
        response.untranslatedSpans?.length ||
        response.targetSignLocale !== 'LIBRAS-BR' ||
        response.items.some((item) =>
          ['PRESERVED_NUMBER_TIME', 'UNCOVERED_TEXT'].includes(item.tokenKind ?? ''),
        )
      ) {
        this.notice.set('Esta resposta não tem cobertura completa. Tente uma frase mais simples.');
        return;
      }
      const queue = expandPlaybackItemsToQueue(
        response.items,
        base,
        response.crossFadeSeconds,
        response.targetSignLocale,
      );
      if (!queue.length || response.items.some((item) => !item.isFingerspelling && !item.clipUrl)) {
        this.notice.set('Não há animação para a resposta inteira. Tente outra frase.');
        return;
      }
      this.queue.set(queue);
      this.output.set(text);
      this.notice.set(
        'Sequência experimental gerada. A tradução em Libras ainda precisa de revisão.',
      );
      afterNextRender(
        () => {
          if (this.output() === text && this.queue() === queue) this.avatar()?.playSequence(queue);
        },
        { injector: this.injector },
      );
    } catch {
      if (this.request === request)
        this.notice.set(
          'Não foi possível traduzir agora. Sua resposta foi mantida; tente novamente.',
        );
    } finally {
      clearTimeout(timeout);
      if (this.request === request) {
        this.request = null;
        this.busy.set(false);
      }
    }
  }

  showExample() {
    if (this.busy() || !this.question()) return;
    const example = findLocalLibrasDemo(this.reply().trim());
    if (!example) {
      this.notice.set('Não há vídeo gravado para esta resposta. Tente sinalizar pelo avatar.');
      return;
    }
    this.clearOutput();
    this.video.set(example);
    this.output.set(this.reply().trim());
    this.notice.set(
      'Vídeo gravado de exemplo, não tradução ao vivo. A revisão linguística é pendente.',
    );
  }

  editReply(value: string) {
    if (this.busy()) return;
    this.reply.set(value);
    this.clearOutput();
    this.notice.set('');
  }

  cancelRequest() {
    this.request?.abort();
    this.request = null;
    this.busy.set(false);
    this.clearOutput();
    this.notice.set('Tradução cancelada. Sua resposta foi mantida.');
  }

  finishTurn() {
    if (!this.question() || !this.output() || this.busy()) return;
    if (
      this.video()
        ? !this.videoEnded()
        : !this.queue().length || this.played() < this.queue().length
    )
      return;
    const exchange: Exchange = {
      question: this.question(),
      answer: this.output(),
      rendering: this.video() ? 'video' : 'avatar',
    };
    this.completed.update((rows) => [...rows, exchange]);
    this.clearOutput();
    this.reply.set('');
    this.question.set('');
    this.notice.set('Turno registrado. Sinalize a próxima frase.');
  }

  reset() {
    this.cancelRequest();
    this.reader()?.reset();
    this.completed.set([]);
    this.draft.set('');
    this.question.set('');
    this.reply.set('');
    this.notice.set('');
  }

  ngOnDestroy() {
    this.request?.abort();
    this.request = null;
  }
}
