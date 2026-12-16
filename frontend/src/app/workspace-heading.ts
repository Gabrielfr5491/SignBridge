import { ChangeDetectionStrategy, Component, input } from '@angular/core';
import { IconComponent } from './atendimento/shared';

@Component({
  selector: 'sb-workspace-heading',
  imports: [IconComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <div class="heading">
      <sb-icon [name]="icon()" />
      <div>
        <h1>
          {{ title() }}
          @if (beta()) {
            <span class="sb-beta-tag">Beta</span>
          }
        </h1>
        <p>{{ description() }}</p>
      </div>
    </div>
    <ng-content />
  `,
  styles: `
    :host {
      display: flex;
      align-items: center;
      justify-content: space-between;
      flex-wrap: wrap;
      gap: 20px;
      padding-block: clamp(24px, 3vw, 42px);
      color: white;
      background: var(--blue);
      box-shadow: 0 0 0 100vmax var(--blue);
      clip-path: inset(0 -100vmax);
    }
    .heading {
      min-width: 0;
      display: flex;
      align-items: center;
      gap: 22px;
      flex: 1 1 410px;
    }
    sb-icon {
      background: var(--sky);
      color: #132452;
      width: 68px;
      height: 68px;
      align-items: center;
      justify-content: center;
      border-radius: 22px 24px 22px 8px;
    }
    .heading > div {
      min-width: 0;
      overflow-wrap: anywhere;
    }
    h1 {
      margin: 0;
      letter-spacing: -0.04em;
      font-size: clamp(1.95rem, 3.1vw, 2.75rem);
      font-weight: 800;
      line-height: 1.12;
    }
    p {
      margin: 8px 0 0;
      color: #e6f2ff;
      max-width: 68ch;
      font-size: 1rem;
      line-height: 1.5;
    }
    .sb-beta-tag {
      vertical-align: middle;
      padding: 3px 9px;
    }
    @media (min-width: 901px) and (max-height: 850px) {
      :host {
        padding-block: 20px;
      }
    }
    @media (max-width: 680px) {
      sb-icon {
        display: none;
      }
      p {
        font-size: 0.93rem;
      }
    }
  `,
})
export class WorkspaceHeadingComponent {
  readonly icon = input.required<IconComponent['name']>();
  readonly title = input.required<string>();
  readonly description = input.required<string>();
  readonly beta = input(false);
}
