import { ChangeDetectionStrategy, Component } from '@angular/core';
import { RouterLink } from '@angular/router';
import { BrandComponent, IconComponent } from './shared';

@Component({
  selector: 'sb-demo',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, BrandComponent, IconComponent],
  template: ` <main id="main-content" class="shell" tabindex="-1">
    <sb-brand />
    <p class="label">Recepção fictícia</p>
    <h1>Experimente em duas telas</h1>
    <p>Esta simulação usa texto. Os vídeos em Libras ainda precisam de validação.</p>
    <section>
      <h2>1. Equipe</h2>
      <p>
        Abra o balcão com a chave da equipe. Mostre o QR Code e o código temporário para a outra
        pessoa.
      </p>
      <a routerLink="/atendimento/equipe" class="btn">Área do atendente <sb-icon name="arrow" /></a>
    </section>
    <section>
      <h2>2. Visitante</h2>
      <p>
        Em outra tela, leia o QR Code ou abra a entrada abaixo. Digite o código e confirme a
        pergunta sobre a retirada do documento.
      </p>
      <a routerLink="/atendimento/recepcao" class="btn secondary"
        >Entrada da unidade <sb-icon name="arrow"
      /></a>
    </section>
    <p><a routerLink="/atendimento/admin">Administrar unidades</a></p>
  </main>`,
})
export class DemoComponent {}
