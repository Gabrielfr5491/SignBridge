import { ChangeDetectionStrategy, Component, signal } from '@angular/core';

@Component({
  selector: 'sb-root',
  standalone: true,
  templateUrl: './app.component.html',
  styleUrl: './app.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AppComponent {
  readonly title = signal('SignBridge 3D');
  readonly subtitleText = signal('Sistema pronto. Aguardando inicialização das próximas etapas.');
}
