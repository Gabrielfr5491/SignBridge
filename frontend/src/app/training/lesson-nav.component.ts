import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';
@Component({
  selector: 'sb-lesson-nav',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <nav class="lesson-nav" aria-label="Etapas da aula">
      @for (label of phases; track label; let i = $index) {
        <button
          type="button"
          [attr.aria-current]="currentPhase() === i ? 'step' : null"
          [disabled]="i === 2 && !canPractice()"
          (click)="navigate.emit(i)"
        >
          <span>{{ i + 1 }}</span>{{ label }}
        </button>
      }
    </nav>
  `,
  styles: `
    .lesson-nav {
      display: grid;
      grid-template-columns: repeat(4, minmax(0, 1fr));
      gap: 8px;
      button {
        display: flex;
        min-height: 48px;
        gap: 8px;
        justify-content: center;
        align-items: center;
        border: 0;
        border-bottom: 3px solid var(--line);
        color: var(--sb-text-secondary);
        font: inherit;
        font-weight: 700;
        cursor: pointer;
        background: transparent;
        padding: 6px 0 10px;
        span {
          display: grid;
          place-items: center;
          min-width: 1.8em;
          height: 1.8em;
          border-radius: 50%;
          background: var(--soft);
        }
        &:hover:not(:disabled) {
          background: var(--soft);
        }
        &:disabled {
          cursor: not-allowed;
          text-decoration: line-through;
        }
        &[aria-current] {
          border-color: var(--green);
          color: var(--green);
        }
        &[aria-current] span {
          background: var(--sb-action);
          color: var(--sb-action-ink);
        }
      }
    }
    @media (max-width: 620px) {
      .lesson-nav {
        grid-template-columns: repeat(auto-fit, minmax(min(100%, 4.25rem), 1fr));
        gap: 4px;
      }
      .lesson-nav button {
        flex-direction: column;
        font-size: 0.83rem;
        gap: 4px;
      }
    }
  `,
})
export class LessonNavComponent {
  readonly currentPhase = input.required<number>();
  readonly canPractice = input.required<boolean>();
  readonly navigate = output<number>();
  readonly phases = ['Escolher', 'Observar', 'Praticar', 'Revisar'];
}
