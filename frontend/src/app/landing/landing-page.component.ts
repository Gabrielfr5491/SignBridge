import {
  ChangeDetectionStrategy,
  ChangeDetectorRef,
  Component,
  computed,
  ElementRef,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { followUps, scenarios } from '../atendimento/scenarios';
import { IconComponent } from '../atendimento/shared';
import { RouterLink } from '@angular/router';
import { ShellStatusService } from '../config/shell-status.service';
import { findLocalLibrasDemo, SERVICE_DEMO_PHRASES } from '../translation/libras-demo-catalog';
import { ReadingCreditsComponent } from '../translation/reading-credits.component';

@Component({
  selector: 'sb-landing-page',
  standalone: true,
  imports: [IconComponent, ReadingCreditsComponent, RouterLink],
  templateUrl: './landing-page.component.html',
  styleUrl: './landing-page.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class LandingPageComponent {
  readonly energy = scenarios[0];
  readonly otherScenarios = scenarios.slice(1);
  readonly energySamples = [
    this.energy.question,
    ...followUps[this.energy.id].map((item) => item.question),
  ];
  readonly servicePhrases = SERVICE_DEMO_PHRASES;

  private readonly shellStatus = inject(ShellStatusService);
  private readonly changeDetector = inject(ChangeDetectorRef);
  private readonly demoVideoRef =
    viewChild.required<ElementRef<HTMLVideoElement>>('landingDemoVideo');

  readonly exampleDraft = signal(this.energy.question as string);
  readonly exampleConfirmed = signal('');

  readonly selectedPhrase = signal(SERVICE_DEMO_PHRASES[0]);
  /** Before the first play the poster stays clean, without the browser's player bar. */
  readonly started = signal(false);
  readonly hasDemoVideoError = signal(false);
  readonly activeDemo = computed(() => findLocalLibrasDemo(this.selectedPhrase())!);

  readonly health = this.shellStatus.apiHealth;
  readonly isApiOffline = computed(() => this.shellStatus.apiHealth() === 'offline');

  editExample(value: string): void {
    this.exampleDraft.set(value);
    this.exampleConfirmed.set('');
  }

  confirmExample(event: Event): void {
    event.preventDefault();
    const message = this.exampleDraft().trim();
    if (message) this.exampleConfirmed.set(message);
  }

  playPhrase(phrase: string): void {
    const video = this.demoVideoRef().nativeElement;
    const failed = this.hasDemoVideoError();
    this.hasDemoVideoError.set(false);
    this.selectedPhrase.set(phrase);
    this.started.set(true);
    // Update the source while this click still counts as a user gesture.
    this.changeDetector.detectChanges();

    if (failed) {
      video.load();
    } else {
      video.currentTime = 0;
    }
    video.scrollIntoView?.({ block: 'nearest' });
    void video.play().catch(() => {
      // A rejected play attempt is not a file error; the manual controls stay usable.
      if (video.error) this.hasDemoVideoError.set(true);
    });
  }
}
