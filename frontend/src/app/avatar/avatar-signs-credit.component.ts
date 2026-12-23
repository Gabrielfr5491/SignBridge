import { ChangeDetectionStrategy, Component } from '@angular/core';

/** The licence of the signs asks for this wherever the avatar signs in Libras. */
@Component({
  selector: 'sb-avatar-signs-credit',
  standalone: true,
  template: `
    <p data-testid="avatar-signs-credit">
      Os sinais em Libras do avatar vêm do
      <a
        href="https://huggingface.co/datasets/PM-Monte/libras-livre-sinais"
        target="_blank"
        rel="noopener"
        >dicionário livre do VLibras</a
      >
      (LAViD-UFPB), licença
      <a href="https://www.gnu.org/licenses/gpl-3.0.html" target="_blank" rel="noopener">GPL-3.0</a
      >, adaptados ao nosso personagem. Este site não é o VLibras e não tem o endosso dele.
    </p>
  `,
  styles: `
    p {
      margin: 0;
      font-size: 0.8125rem;
      line-height: 1.5;
      color: var(--sb-text-secondary);
    }
  `,
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AvatarSignsCreditComponent {}
