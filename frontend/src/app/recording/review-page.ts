import {
  ChangeDetectionStrategy,
  Component,
  computed,
  inject,
  OnInit,
  signal,
} from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Cloud } from '../account/cloud';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import { MotionFrame, unpack } from './motion';
import { MotionFigureComponent } from './motion-figure';
import { SignDemoComponent } from './sign-demo';

interface Item {
  /** Phrases of the list of /gravar have one. A sign confirmed in the translator is only known by its name. */
  id?: string;
  text: string;
  /** Name of the avatar sign, or null for a sentence. */
  sign: string | null;
  people: number;
  takes: number;
  pending: number;
  approved: number;
}
interface Summary {
  signers: number;
  phrases: Item[];
  signs: Item[];
}
interface Take {
  id: string;
  signer: string;
  use: 'daily' | 'learning';
  hand: 'right' | 'left';
  region: string | null;
  status: 'pending' | 'approved' | 'rejected';
  created: string;
}
/** Few open signs at a time reach seven people sooner than thousands of them. */
const SIGNS_PER_OPENING = 100;
/** The recognition tests showed a clear gain up to seven people per sign. */
const PEOPLE_GOAL = 7;

@Component({
  selector: 'sb-review-page',
  imports: [
    DatePipe,
    RouterLink,
    WorkspaceHeadingComponent,
    MotionFigureComponent,
    SignDemoComponent,
  ],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './review-page.html',
  styleUrl: './review-page.scss',
})
export class ReviewPageComponent implements OnInit {
  readonly cloud = inject(Cloud);
  readonly goal = PEOPLE_GOAL;
  readonly summary = signal<Summary | null>(null);
  readonly lists = computed(() => {
    const data = this.summary();
    return [
      { title: 'Frase ou sinal', items: data?.phrases ?? [] },
      { title: 'Sinal confirmado no tradutor', items: data?.signs ?? [] },
    ].filter((list) => list.items.length);
  });
  readonly item = signal<Item | null>(null);
  readonly takes = signal<Take[]>([]);
  readonly current = signal<Take | null>(null);
  readonly frames = signal<MotionFrame[] | null>(null);
  readonly removing = signal(false);
  /** The avatar shows how the sign should be. */
  readonly comparing = signal(false);
  readonly busy = signal(false);
  readonly note = signal('');
  readonly statuses = { pending: 'Falta conferir', approved: 'Aprovada', rejected: 'Recusada' };

  ngOnInit() {
    if (this.cloud.session()) void this.run(() => this.loadSummary());
  }

  person(take: Take): number {
    return [...new Set(this.takes().map((item) => item.signer))].indexOf(take.signer) + 1;
  }
  complete() {
    return this.summary()?.phrases.filter((phrase) => phrase.people >= PEOPLE_GOAL).length ?? 0;
  }
  approved() {
    return this.lists()
      .flatMap((list) => list.items)
      .reduce((sum, item) => sum + item.approved, 0);
  }

  open(item: Item) {
    return this.run(async () => {
      this.item.set(item);
      this.comparing.set(false);
      await this.loadTakes(item);
      await this.showNext();
    });
  }

  close() {
    this.item.set(null);
    this.current.set(null);
    this.frames.set(null);
    return this.run(() => this.loadSummary());
  }

  show(take: Take) {
    return this.run(() => this.load(take));
  }

  review(status: Take['status']) {
    const take = this.current();
    if (!take) return Promise.resolve();
    return this.run(async () => {
      await this.cloud.recordings('review', { id: take.id, status });
      this.takes.update((takes) =>
        takes.map((item) => (item.id === take.id ? { ...item, status } : item)),
      );
      await this.showNext();
    });
  }

  /** For recordings that were not made in good faith: everything from that person goes away. */
  removePerson() {
    const take = this.current();
    const item = this.item();
    if (!take || !item) return Promise.resolve();
    return this.run(async () => {
      await this.cloud.recordings('remove', { signer: take.signer });
      await this.loadTakes(item);
      await this.showNext();
    });
  }

  openSigns() {
    return this.summary()?.phrases.filter((phrase) => phrase.sign).length ?? 0;
  }

  /** Asks people for the next avatar signs, customer service first. */
  addSigns() {
    return this.run(async () => {
      const { default: list } = await import('./sign-list.json');
      const open = new Set(this.summary()?.phrases.map((phrase) => phrase.sign));
      const signs = list
        .filter(([sign]) => !open.has(sign))
        .slice(0, SIGNS_PER_OPENING)
        .map(([sign, text]) => ({ sign, text }));
      await this.cloud.recordings('open', { signs });
      await this.loadSummary();
      this.note.set(
        signs.length
          ? signs.length + ' sinais entraram na lista.'
          : 'Todos os sinais do avatar já estão na lista.',
      );
    });
  }

  download() {
    return this.run(async () => {
      const takes: { id: string }[] = [];
      for (;;) {
        const page = await this.cloud.recordings<{ id: string }[]>('export', {
          after: takes.at(-1)?.id ?? null,
        });
        if (!page.length) break;
        takes.push(...page);
        this.note.set('Baixando… ' + takes.length + ' gravações');
      }
      if (!takes.length) {
        this.note.set('Ainda não há gravações aprovadas.');
        return;
      }
      const url = URL.createObjectURL(
        new Blob([JSON.stringify({ format: 'signbridge-recordings', version: 1, takes })], {
          type: 'application/json',
        }),
      );
      const link = document.createElement('a');
      link.href = url;
      link.download = 'gravacoes-signbridge.json';
      link.click();
      setTimeout(() => URL.revokeObjectURL(url), 10000);
      this.note.set(takes.length + ' gravações baixadas.');
    });
  }

  private async loadSummary() {
    this.summary.set(await this.cloud.recordings<Summary>('summary'));
  }
  private async loadTakes({ id, sign }: Item) {
    this.takes.set(await this.cloud.recordings<Take[]>('takes', id ? { phrase: id } : { sign }));
  }
  private async showNext() {
    const takes = this.takes();
    const next = takes.find((take) => take.status === 'pending');
    if (next) await this.load(next);
    else {
      this.current.set(null);
      this.frames.set(null);
      this.note.set(takes.length ? 'Tudo conferido aqui.' : 'Ainda não há gravações aqui.');
    }
  }
  private async load(take: Take) {
    this.removing.set(false);
    const data = await this.cloud.recordings<string | null>('take', { id: take.id });
    this.current.set(take);
    this.frames.set(data ? unpack(data) : null);
    if (!data) this.note.set('Esta gravação foi apagada por quem gravou.');
  }

  private async run(work: () => Promise<void>) {
    if (this.busy()) return;
    this.busy.set(true);
    this.note.set('');
    try {
      await work();
    } catch (error) {
      const status = error instanceof Error ? error.message : '';
      this.note.set(
        status === '403'
          ? 'Esta conta não pode conferir gravações.'
          : status === '401'
            ? 'Sua sessão terminou. Entre de novo.'
            : 'Não foi possível carregar. Tente de novo.',
      );
    } finally {
      this.busy.set(false);
    }
  }
}
