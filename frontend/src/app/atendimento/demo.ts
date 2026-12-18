import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  inject,
  signal,
  computed,
  viewChild,
} from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import { IconComponent } from './shared';
import { CameraComponent } from './camera';
import { Exchange, followUps, scenarios } from './scenarios';

type Phase = 'choose' | 'review' | 'reply';

@Component({
  selector: 'sb-demo',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [CameraComponent, RouterLink, WorkspaceHeadingComponent, IconComponent],
  templateUrl: './demo.html',
  styleUrl: './demo.scss',
})
export class DemoComponent {
  readonly scenarios = scenarios;
  private readonly initial = inject(ActivatedRoute).snapshot.queryParamMap.get('cenario');
  readonly current = signal(scenarios.find((item) => item.id === this.initial) ?? scenarios[0]);
  readonly phase = signal<Phase>(this.initial === this.current().id ? 'review' : 'choose');

  readonly history = signal<Exchange[]>([]);
  readonly choices = computed<Exchange[]>(() => [this.current(), ...followUps[this.current().id]]);
  readonly prompts = computed(() => this.choices().map((choice) => choice.question));
  readonly draft = signal<Exchange | null>(null);
  readonly camera = viewChild(CameraComponent);
  readonly useCamera = signal(false);
  readonly emptyClips = {};
  readonly preview = viewChild<ElementRef<HTMLElement>>('review');
  readonly log = viewChild<ElementRef<HTMLElement>>('log');
  propose(question: string) {
    if (this.draft() || this.phase() !== 'reply') return;
    const option = this.choices().find((item) => item.question === question);
    if (!option) return;
    this.camera()?.clearDraft();
    this.draft.set(option);
    requestAnimationFrame(() => this.preview()?.nativeElement.scrollIntoView({ block: 'center' }));
  }
  confirm() {
    const item = this.draft();
    if (!item) return;
    this.history.update((rows) => [...rows.slice(-19), item]);
    this.cancel();
    requestAnimationFrame(() => {
      const el = this.log()?.nativeElement;
      if (el) {
        el.scrollTop = el.scrollHeight;
        el.scrollIntoView({ block: 'nearest' });
      }
    });
  }
  cancel() {
    this.camera()?.clearDraft();
    this.draft.set(null);
  }
  go(phase: Phase, heading: HTMLElement) {
    if (phase === 'choose') {
      this.camera()?.stop();
      this.useCamera.set(false);
      this.history.set([]);
      this.cancel();
    }
    if (phase === 'reply' && !this.useCamera()) this.history.set([this.current()]);
    this.phase.set(phase);
    heading.focus({ preventScroll: true });
    heading.scrollIntoView({ block: 'nearest' });
  }
}
