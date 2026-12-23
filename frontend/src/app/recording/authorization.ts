import { ChangeDetectionStrategy, Component, input, output } from '@angular/core';

/** Change them whenever the text of authorization.html changes: each person is stored with the text they accepted. */
export const CONSENT_VERSION = '2026-12-23';
export const TRANSLATOR_CONSENT_VERSION = '2026-12-23-tradutor';

export interface Authorization {
  /** What the database keeps about the person. It refuses who did not check both boxes. */
  answers: Record<string, unknown>;
  /** Keep the code in this browser. */
  remember: boolean;
}

/** What is stored, what for, who sees it and how to delete it. Nothing is stored before the person agrees. */
@Component({
  selector: 'sb-authorization',
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './authorization.html',
  styleUrl: './authorization.scss',
})
export class AuthorizationComponent {
  /** The translator only keeps the signs that the person chooses, so its text is another one. */
  readonly translator = input(false);
  /** This person already answered the questions, and only has to agree with the text. */
  readonly known = input(false);
  readonly canRemember = input(false);
  readonly busy = input(false);
  readonly action = input.required<string>();
  readonly authorized = output<Authorization>();

  readonly states = [
    'AC AL AM AP BA CE DF ES GO MA MG MS MT PA PB PE PI PR RJ RN RO RR RS SC SE SP TO',
  ].flatMap((list) => list.split(' '));

  submit(form: HTMLFormElement): void {
    const values = new FormData(form);
    this.authorized.emit({
      remember: values.has('remember'),
      answers: {
        consent: values.has('consent'),
        adult: values.has('adult'),
        version: this.translator() ? TRANSLATOR_CONSENT_VERSION : CONSENT_VERSION,
        ...(this.known() ? {} : { use: values.get('use'), hand: values.get('hand') }),
        ...(this.translator() ? { translator: true } : { region: values.get('region') }),
      },
    });
  }
}
