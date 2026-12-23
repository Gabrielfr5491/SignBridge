import {
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  input,
  signal,
  viewChild,
} from '@angular/core';
import { Authorization, AuthorizationComponent } from './authorization';
import { serviceProblem, storedCode } from './contributor';
import { Teaching } from './teaching.service';

type Step = 'known' | 'authorize' | 'agree' | 'code' | 'erased';

/** Says all the time whether the site is learning from the person, and lets them turn it on, off and delete it. */
@Component({
  selector: 'sb-teach-signs',
  imports: [AuthorizationComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './teach-signs.html',
  styleUrl: './teach-signs.scss',
  host: { '[hidden]': '!offered() && !teaching.code() && !step()' },
})
export class TeachSignsComponent {
  readonly teaching = inject(Teaching);
  /** There are signs to choose, so this is the moment to ask. */
  readonly offered = input(false);
  /** The camera is on. */
  readonly live = input(false);

  readonly status = computed(() => {
    if (this.teaching.paused())
      return this.live()
        ? 'O site parou de aprender. Ainda é você?'
        : 'O site parou de aprender porque a câmera foi desligada.';
    const sent = this.teaching.sent();
    return (
      (this.teaching.learning()
        ? 'O site está aprendendo com você'
        : 'Nesta vez o site não aprende') +
      ` · ${sent} ${sent === 1 ? 'sinal enviado' : 'sinais enviados'}`
    );
  });
  readonly warning = computed(() => {
    const waiting = this.teaching.waiting();
    return waiting ? `Sem internet. Falta enviar ${waiting}.` : this.teaching.note();
  });

  readonly step = signal<Step | null>(null);
  readonly busy = signal(false);
  readonly note = signal('');
  readonly copied = signal(false);
  readonly confirming = signal(false);
  /** This browser already remembers somebody, and would forget their code. */
  readonly canRemember = signal(true);
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  private readonly title = viewChild<ElementRef<HTMLElement>>('title');

  open(): void {
    const stored = storedCode() !== null;
    this.canRemember.set(!stored);
    this.show(this.teaching.code() ? 'code' : stored ? 'known' : 'authorize');
    this.dialog().nativeElement.showModal();
  }

  show(step: Step): void {
    this.note.set('');
    this.copied.set(false);
    this.confirming.set(false);
    this.step.set(step);
    setTimeout(() => this.title()?.nativeElement.focus());
  }

  recognize(): Promise<void> {
    return this.run(async () => {
      const result = await this.teaching.recognize();
      if (result === 'started') this.dialog().nativeElement.close();
      else if (result === 'agree') this.show('agree');
      else {
        this.canRemember.set(true);
        this.show('authorize');
        this.note.set('O código que este aparelho lembrava foi apagado.');
      }
    });
  }

  authorize(authorization: Authorization): Promise<void> {
    return this.run(async () => {
      if (this.step() === 'agree') await this.teaching.agree(authorization);
      else await this.teaching.join(authorization);
      this.show('code');
    });
  }

  turnOff(): void {
    this.teaching.stop();
    this.dialog().nativeElement.close();
  }

  erase(): Promise<void> {
    return this.run(async () => {
      await this.teaching.erase();
      this.show('erased');
    });
  }

  async copy(): Promise<void> {
    try {
      await navigator.clipboard.writeText(this.teaching.code() ?? '');
      this.copied.set(true);
    } catch {
      this.note.set('Não foi possível copiar. Selecione o código e copie.');
    }
  }

  private async run(work: () => Promise<void>): Promise<void> {
    if (this.busy()) return;
    this.busy.set(true);
    this.note.set('');
    try {
      await work();
    } catch (error) {
      this.note.set(serviceProblem(error));
    } finally {
      this.busy.set(false);
    }
  }
}
