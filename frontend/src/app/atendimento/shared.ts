import { ChangeDetectionStrategy, Component, Input } from '@angular/core';
import { Params, RouterLink } from '@angular/router';

@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'sb-brand',
  imports: [RouterLink],
  template:
    '<a routerLink="/" [queryParams]="params" class="brand"><img class="sb-brand-svg" src="favicon.svg" width="44" height="44" alt=""><span class="sb-title">SignBridge</span></a>',
})
export class BrandComponent {
  @Input() params: Params = {};
}

const icons = {
  translate: 'M2 5h12M8 2v3M12 5c-1 6-5 10-10 12M5 9c1 3 4 6 7 7M12 22l5-12 5 12M14 18h6',
  frame:
    'M3 8V3h5m8 0h5v5M3 16v5h5m8 0h5v-5M9 9a3 3 0 1 0 6 0 3 3 0 1 0-6 0M6 17q6-6 12 0M5 10v3m14-3v3',
  arrow: 'M4 12h16m-7-7 7 7-7 7',
  chat: 'M3 5q0-2 2-2h9q2 0 2 2v7q0 2-2 2h-4l-4 3v-3H5q-2 0-2-2z M20 8v9q0 1-2 1h-1v3l-4-3h-2',
  review: 'M12 20H5V3h12v6M8 7h5M8 11h2 M19 15a3.5 3.5 0 1 1-7 0 3.5 3.5 0 1 1 7 0M18 18l4 4',
  check: 'M5 12l5 5L20 6',
  exit: 'M10 3H4v18h6M9 12h12m-5-5 5 5-5 5',
  reply: 'M3 17V7q0-3 3-3h12q3 0 3 3v10q0 2-2 2H8l-5 2zM12 8v7m-3-3 3 3 3-3',
  desk: 'M2 19h20M4 16a8 8 0 1 1 16 0H4ZM12 8V5m-2 0h4',
  store:
    'M4 11v10h16V11M2 9l2-6h16l2 6a3.33 3.33 0 0 1-6.66 0 3.34 3.34 0 0 1-6.68 0A3.33 3.33 0 0 1 2 9ZM9 21v-6h6v6',
  power: 'M13 2 5 13h6l-1 9 9-12h-6z',
  play: 'M8 5v14l11-7z',
  campus: 'M2 9l10-5 10 5-10 5L2 9Zm4 3v5q6 5 12 0v-5M22 9v7',
};
@Component({
  changeDetection: ChangeDetectionStrategy.OnPush,
  selector: 'sb-icon',
  template:
    '<svg width="24" height="24" viewBox="0 0 24 24" fill="none" stroke="currentColor" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" aria-hidden="true"><path [attr.d]="icons[name]"/></svg>',
})
export class IconComponent {
  readonly icons = icons;
  @Input({ required: true }) name!: keyof typeof icons;
}
