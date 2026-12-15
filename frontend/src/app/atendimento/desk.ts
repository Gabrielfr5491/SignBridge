import {
  ChangeDetectionStrategy,
  Component,
  HostListener,
  inject,
  OnDestroy,
  signal,
} from '@angular/core';
import { ActivatedRoute } from '@angular/router';
import { HubConnectionBuilder, HubConnectionState, LogLevel } from '@microsoft/signalr';
import { resolveConfiguredApiBaseUrl } from '../config/api-base-url';
import { BrandComponent, IconComponent } from './shared';

interface Turn {
  operation: string;
  role: 'staff' | 'visitor';
  item: 'retirar-documento' | 'balcao-2';
}
interface View {
  status: 'open' | 'active';
  connected: boolean;
  code: string | null;
  until: string;
  turns: Turn[];
}
interface Ticket {
  token: string;
  state: View;
}
interface Pending {
  id: string;
  index: number;
}

function operationId() {
  // getRandomValues also works on isolated HTTP test networks.
  const bytes = crypto.getRandomValues(new Uint8Array(16));
  bytes[6] = (bytes[6] & 15) | 64;
  bytes[8] = (bytes[8] & 63) | 128;
  return Array.from(bytes, (b) => b.toString(16).padStart(2, '0'))
    .join('')
    .replace(/^(........)(....)(....)(....)/, '$1-$2-$3-$4-');
}

@Component({
  selector: 'sb-desk',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [BrandComponent, IconComponent],
  templateUrl: './desk.html',
  styleUrl: './desk.css',
})
export class DeskComponent implements OnDestroy {
  readonly staff = inject(ActivatedRoute).snapshot.data['staff'] === true;
  readonly url = location.origin + '/atendimento/recepcao';
  readonly messages = {
    'retirar-documento': 'Onde retiro meu documento?',
    'balcao-2': 'Retirada no balcão 2',
  };
  readonly item = this.staff ? 'balcao-2' : 'retirar-documento';
  readonly qr = signal('');
  readonly state = signal<View | null>(null);
  readonly busy = signal(false);
  readonly offline = signal(false);
  readonly notice = signal('');
  readonly reviewing = signal(false);
  readonly outside = signal(false);
  private token = '';
  private pending?: Pending;
  private timer?: number;
  private syncing = false;
  private revision = 0;
  private readonly api = resolveConfiguredApiBaseUrl();
  private readonly hub = new HubConnectionBuilder()
    .withUrl(this.api + '/hubs/atendimento')
    .configureLogging(LogLevel.None)
    .withAutomaticReconnect([0, 1000, 3000, 5000, 10000])
    .build();

  constructor() {
    this.hub.onreconnecting(() => this.offline.set(true));
    this.hub.onreconnected(() => void this.sync(true));
    this.hub.onclose(() => {
      if (this.token) this.offline.set(true);
    });
    if (this.staff) {
      void import('qrcode')
        .then((qr) => qr.default.toDataURL(this.url, { width: 240, margin: 4 }))
        .then((url) => this.qr.set(url))
        .catch(() => this.qr.set(''));
    }
  }

  async enter(event: Event, input: HTMLInputElement) {
    event.preventDefault();
    if (this.busy()) return;
    const revision = this.revision;
    this.busy.set(true);
    this.notice.set('');
    const value = this.staff ? input.value : input.value.trim().toUpperCase();
    input.value = '';
    try {
      if (this.hub.state === HubConnectionState.Disconnected) await this.hub.start();
      if (revision !== this.revision) return;
      const ticket = await this.hub.invoke<Ticket>(this.staff ? 'Open' : 'Join', value);
      if (revision !== this.revision) {
        this.closeRemote(ticket.token);
        return;
      }
      this.token = ticket.token;
      this.offline.set(false);
      this.state.set(ticket.state);
      this.timer = window.setInterval(() => void this.sync(), 1200);
    } catch {
      if (revision === this.revision)
        this.notice.set(
          this.hub.state !== HubConnectionState.Connected
            ? 'Sem conexão. Tente novamente.'
            : this.staff
              ? 'Verifique a chave da equipe ou aguarde a liberação do balcão.'
              : 'Código inválido ou vencido. Peça um novo código à equipe.',
        );
    } finally {
      this.busy.set(false);
    }
  }

  private accept(state: View) {
    if (state.turns.length < (this.state()?.turns.length ?? 0)) return;
    if (this.pending && state.turns.length > this.pending.index) {
      this.discard();
      this.notice.set('');
    }
    this.state.set(state);
    this.offline.set(!navigator.onLine);
  }

  private async sync(resume = false) {
    const token = this.token;
    const view = this.state();
    if (!token || !view) return;
    if (Date.parse(view.until) <= Date.now() && this.offline()) {
      this.end('Atendimento expirado.');
      return;
    }
    if (this.syncing || this.busy() || !navigator.onLine) return;
    this.syncing = true;
    try {
      if (this.hub.state === HubConnectionState.Disconnected) {
        await this.hub.start();
        resume = true;
      }
      if (this.hub.state !== HubConnectionState.Connected || this.token !== token) return;
      const next = await this.hub.invoke<View>(
        resume || this.offline() ? 'Resume' : 'State',
        token,
      );
      if (this.token === token) this.accept(next);
    } catch (error) {
      if (this.token !== token) return;
      if (String(error).includes('Acesso inválido ou expirado'))
        this.end('Atendimento encerrado ou expirado.', false);
      else this.offline.set(true);
    } finally {
      this.syncing = false;
    }
  }

  async confirm() {
    const state = this.state();
    if (!this.reviewing() || !state?.connected || this.busy() || this.offline()) return;
    const token = this.token;
    const op = (this.pending ??= { id: operationId(), index: state.turns.length });
    this.busy.set(true);
    try {
      const next = await this.hub.invoke<View>(
        'Confirm',
        token,
        op.id,
        op.index,
        this.item,
        'recepcao-1',
      );
      if (token === this.token) this.accept(next);
    } catch {
      if (token === this.token) {
        this.notice.set('Envio sem confirmação. Confira o histórico antes de tentar novamente.');
        this.offline.set(true);
      }
    } finally {
      this.busy.set(false);
    }
  }

  discard() {
    this.reviewing.set(false);
    this.pending = undefined;
    this.outside.set(false);
  }

  @HostListener('window:offline') lost() {
    this.offline.set(true);
  }
  @HostListener('window:online') online() {
    void this.sync(true);
  }
  @HostListener('window:pagehide') leave() {
    this.end('');
  }
  ngOnDestroy() {
    this.leave();
  }

  private closeRemote(token: string) {
    const body = new Blob([JSON.stringify({ token })], { type: 'application/json' });
    if (!navigator.sendBeacon?.(this.api + '/api/atendimento/encerrar', body))
      void fetch(this.api + '/api/atendimento/encerrar', {
        method: 'POST',
        body,
        keepalive: true,
      }).catch(() => undefined);
  }

  end(message = 'Atendimento encerrado.', notify = true) {
    const token = this.token;
    this.revision++;
    this.token = '';
    clearInterval(this.timer);
    this.discard();
    this.state.set(null);
    this.notice.set(message);
    if (notify && token) this.closeRemote(token);
    void this.hub.stop();
  }
}
