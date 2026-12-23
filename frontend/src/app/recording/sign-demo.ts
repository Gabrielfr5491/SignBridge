import {
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  input,
  untracked,
  viewChild,
} from '@angular/core';
import { AvatarViewerComponent } from '../avatar/avatar-viewer.component';
import { resolveSignBridgeApiBaseUrl } from '../config/api-base-url';

/** The avatar does one sign of the library, so that everybody records the same one. */
@Component({
  selector: 'sb-sign-demo',
  imports: [AvatarViewerComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div [hidden]="failed()">
      <sb-avatar-viewer
        [compact]="true"
        focusFraming="hands-face"
        [attr.aria-label]="'Avatar fazendo o sinal ' + text()"
      />
      <button type="button" class="sb-btn" (click)="viewer().repeatLastSequence()">
        Ver de novo
      </button>
      <button
        type="button"
        class="sb-btn"
        [attr.aria-pressed]="viewer().playbackSpeed() < 1"
        (click)="viewer().toggleSlowMotion(); viewer().repeatLastSequence()"
      >
        Mais devagar
      </button>
    </div>
    @if (failed()) {
      <p role="alert">O avatar não abriu. {{ ifFailed() }}</p>
    }
  `,
  styles: `
    :host {
      display: block;
      width: min(100%, 460px);
      margin: 0 auto;
      text-align: center;
    }
    [hidden] {
      display: none;
    }
    sb-avatar-viewer {
      display: block;
      margin-bottom: 10px;
    }
    .sb-btn {
      margin-inline: 4px;

      &[aria-pressed='true'] {
        border: 2px solid var(--sb-accent);
      }
    }
    p {
      margin: 0;
      padding: 10px 14px;
      background: var(--sb-warn-bg);
      color: var(--sb-tutor-warn-text);
      border-radius: var(--sb-radius-sm);
      font-weight: 600;
    }
  `,
})
export class SignDemoComponent {
  readonly sign = input.required<string>();
  readonly text = input.required<string>();
  readonly ifFailed = input('Se você conhece o sinal, pode gravar.');
  readonly viewer = viewChild.required(AvatarViewerComponent);
  readonly failed = computed(
    () => this.viewer().stageState() === 'unavailable' || !!this.viewer().playbackError(),
  );

  constructor() {
    afterRenderEffect(() => {
      const sign = this.sign();
      const viewer = this.viewer();
      untracked(() =>
        viewer.playSequence([
          {
            id: sign,
            label: this.text(),
            conceptId: sign,
            clipUrl: `${resolveSignBridgeApiBaseUrl()}/api/clips/signs/${encodeURIComponent(sign)}.glb`,
            isFingerspelling: false,
            letter: null,
            directionalVector: 'NONE',
            facialExpressionHint: null,
            crossFadeSeconds: 0.22,
          },
        ]),
      );
    });
  }
}
