import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import { IconComponent } from './shared';
import { scenarios } from './scenarios';

type Phase = 'choose' | 'review' | 'reply';

@Component({
  selector: 'sb-demo',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, WorkspaceHeadingComponent, IconComponent],
  templateUrl: './demo.html',
  styleUrl: './demo.scss',
})
export class DemoComponent {
  readonly scenarios = scenarios;
  private readonly initial = inject(ActivatedRoute).snapshot.queryParamMap.get('cenario');
  readonly current = signal(scenarios.find((item) => item.id === this.initial) ?? scenarios[0]);
  readonly phase = signal<Phase>(this.initial === this.current().id ? 'review' : 'choose');

  go(phase: Phase, heading: HTMLElement) {
    this.phase.set(phase);
    heading.focus({ preventScroll: true });
    heading.scrollIntoView({ block: 'nearest' });
  }
}
