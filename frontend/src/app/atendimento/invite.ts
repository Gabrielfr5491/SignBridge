import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { Router, RouterLink } from '@angular/router';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import { topics } from './live-topics';

const productionOrigin = 'https://signbridge-wine-two.vercel.app';
const previewOrigin =
  'https://signbridge-git-codex-contas-supabase-gabrielfr5491s-projects.vercel.app';

export function invitePath(raw: string, origin: string): string | null {
  let url: URL;
  try {
    url = new URL(raw.trim());
  } catch {
    return null;
  }
  if (
    ![origin, productionOrigin, previewOrigin].includes(url.origin) ||
    url.username ||
    url.password
  )
    return null;
  if (/^\/fila\/[a-f0-9]{8}(?:-[a-f0-9]{4}){3}-[a-f0-9]{12}$/i.test(url.pathname))
    return url.pathname;
  if (/^\/atendimento\/recepcao(?:\/[a-z0-9-]+)?$/i.test(url.pathname)) return url.pathname;
  if (url.pathname !== '/demonstracao/ao-vivo' || !/^#sb-[a-f0-9]{32}$/i.test(url.hash))
    return null;
  const cenario = url.searchParams.get('cenario');
  const papel = url.searchParams.get('papel');
  if (!topics.some((item) => item.id === cenario) || (papel !== 'equipe' && papel !== 'visitante'))
    return null;
  return url.pathname + '?' + new URLSearchParams({ cenario: cenario ?? '', papel }) + url.hash;
}

@Component({
  selector: 'sb-invite',
  imports: [RouterLink, WorkspaceHeadingComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <main id="main-content" class="sb-workspace" tabindex="-1">
      <sb-workspace-heading
        title="Entre com seu convite"
        icon="desk"
        description="Abra o link recebido ou escaneie o QR Code com a câmera do celular. Não precisa criar conta."
      />
      <form (submit)="open($event, invitation.value, invitation)">
        <label for="invitation">Link do convite</label>
        <input
          id="invitation"
          #invitation
          type="url"
          inputmode="url"
          required
          maxlength="1024"
          autocomplete="off"
          [attr.aria-invalid]="error() ? 'true' : null"
          [attr.aria-describedby]="error() ? 'invite-error' : null"
          (input)="error.set('')"
        />
        <button class="btn" type="submit">Abrir convite</button>
        <p id="invite-error" role="status">{{ error() }}</p>
      </form>
      <section aria-labelledby="other-ways">
        <h2 id="other-ways">Ainda não tem um link?</h2>
        <p>
          Se estiver em uma unidade, peça o link ou QR Code à equipe. Para uma chamada combinada,
          você pode criar um convite.
        </p>
        <div class="links">
          <a routerLink="/demonstracao/ao-vivo">Criar convite de vídeo</a>
          <a routerLink="/atendimento/recepcao">Tenho um código da unidade</a>
        </div>
      </section>
    </main>
  `,
  styles: `
    form,
    section {
      max-width: 38rem;
    }
    form {
      display: grid;
      gap: 0.55rem;
      margin-block: 1.5rem;
      padding: 1.25rem;
      border: 1px solid var(--line);
      border-radius: var(--sb-radius-md);
      background: var(--paper);
    }
    label {
      font-weight: 750;
    }
    input {
      min-width: 0;
      min-height: 48px;
      padding: 0.6rem 0.8rem;
      color: var(--ink);
      background: var(--paper);
      border: 1px solid var(--sb-border-strong);
      border-radius: 0.65rem;
      font: inherit;
    }
    button {
      justify-self: start;
    }
    #invite-error {
      margin: 0;
    }
    #invite-error:empty {
      display: none;
    }
    .links {
      display: flex;
      flex-wrap: wrap;
      gap: 0.5rem 1rem;
    }
    .links a {
      display: inline-flex;
      align-items: center;
      min-height: 44px;
      text-underline-offset: 0.2em;
    }
  `,
})
export class InviteComponent {
  private readonly router = inject(Router);
  readonly error = signal('');
  open(event: Event, value: string, input: HTMLInputElement) {
    event.preventDefault();
    const path = invitePath(value, window.location.origin);
    if (!path) {
      this.error.set(
        'Este link não é um convite válido do SignBridge. Confira o endereço ou peça um novo à equipe.',
      );
      input.focus();
      return;
    }
    void this.router.navigateByUrl(path);
  }
}
