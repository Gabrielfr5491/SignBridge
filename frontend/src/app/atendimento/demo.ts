import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import { IconComponent } from './shared';

@Component({
  selector: 'sb-demo',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, WorkspaceHeadingComponent, IconComponent],
  template: `<main id="main-content" class="sb-workspace" tabindex="-1">
    <sb-workspace-heading
      title="Experimente em duas telas"
      icon="desk"
      description="Abra o balcão em uma tela e use a outra como visitante da recepção fictícia."
    />
    <div class="steps">
      <section>
        <sb-icon name="desk" />
        <h2>1. Equipe</h2>
        <p>
          Abra o balcão com a chave da equipe. Mostre o QR Code e o código temporário para a outra
          pessoa.
        </p>
        <a routerLink="/atendimento/equipe" class="btn"
          >Área do atendente <sb-icon name="arrow"
        /></a>
      </section>
      <section>
        <sb-icon name="chat" />
        <h2>2. Visitante</h2>
        <p>
          Leia o QR Code ou abra a entrada abaixo. Digite o código e confirme a pergunta sobre a
          retirada do documento.
        </p>
        <a routerLink="/atendimento/recepcao" class="btn"
          >Entrada da unidade <sb-icon name="arrow"
        /></a>
      </section>
    </div>
    <p class="note">Esta simulação usa texto. Os vídeos em Libras ainda precisam de validação.</p>
  </main>`,
  styles: `
    .steps {
      display: grid;
      grid-template-columns: repeat(2, minmax(0, 1fr));
      gap: var(--sb-space-md);
    }
    section {
      padding: clamp(20px, 3vw, 38px);
      border-radius: var(--sb-radius-md);
      background: var(--sb-bg-stage);
      display: flex;
      flex-direction: column;
      align-items: flex-start;
    }
    section + section {
      background: var(--mint);
    }
    h2 {
      margin: 20px 0 10px;
      font-size: 1.65rem;
    }
    p {
      margin: 0 0 24px;
      max-width: 48ch;
    }
    .btn {
      margin-top: auto;
      background: var(--blue);
      max-width: 100%;
      padding-inline: 18px;
    }
    .note {
      max-width: none;
      color: var(--sb-text-secondary);
    }
    @media (max-width: 720px) {
      .steps {
        grid-template-columns: minmax(0, 1fr);
      }
    }
  `,
})
export class DemoComponent {}
