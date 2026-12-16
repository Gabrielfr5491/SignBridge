import { AccessibilityComponent } from '../accessibility';
import { WorkspaceHeadingComponent } from '../workspace-heading';
import {
  ChangeDetectionStrategy,
  Component,
  HostListener,
  OnDestroy,
  computed,
  signal,
} from '@angular/core';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { resolveConfiguredApiBaseUrl } from '../config/api-base-url';
import { BrandComponent } from './shared';

interface Entity {
  id: string;
  name: string;
}
interface Settings {
  name: string;
  owner: string;
  zone: string;
  opens: string;
  closes: string;
  days: number;
  paused: boolean;
  expanded: boolean;
  simulation: boolean;
  camera: boolean;
}
interface Unit {
  id: string;
  organization: string;
  settings: Settings;
  status: string;
  operators: Entity[];
  reviewed: boolean;
  cameraReady: boolean;
  totals: {
    closed: number;
    resolved: number;
    expired: number;
    seconds: number;
    reconnects: number;
    errors: number;
  };
}
interface Dashboard {
  root: boolean;
  organizations: Entity[];
  units: Unit[];
  issuedKey: string | null;
}
interface Command {
  action: string;
  organization?: string;
  unit?: string;
  name?: string;
  settings?: Settings;
  operator?: string;
}
function defaults(): Settings {
  return {
    name: '',
    owner: '',
    zone: 'America/Sao_Paulo',
    opens: '08:00',
    closes: '18:00',
    days: 62,
    paused: true,
    expanded: false,
    simulation: true,
    camera: false,
  };
}
@Component({
  selector: 'sb-admin',
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [
    AccessibilityComponent,
    WorkspaceHeadingComponent,
    BrandComponent,
    FormsModule,
    RouterLink,
  ],
  templateUrl: './admin.html',
  styleUrl: './admin.scss',
})
export class AdminComponent implements OnDestroy {
  readonly state = signal<Dashboard | null>(null);
  readonly organization = signal('');
  readonly units = computed(
    () => this.state()?.units.filter((u) => u.organization === this.organization()) ?? [],
  );
  readonly selected = signal('');
  readonly current = computed(() => this.units().find((u) => u.id === this.selected()));
  readonly busy = signal(false);
  readonly notice = signal('');
  readonly weekdays = ['Dom', 'Seg', 'Ter', 'Qua', 'Qui', 'Sex', 'Sáb'];
  readonly states: Record<string, string> = {
    open: 'Em horário de atendimento',
    closed: 'Fora do horário',
    unstaffed: 'Sem atendentes',
    paused: 'Pausada',
    pending: 'Validação pendente',
  };
  readonly origin = location.origin;
  readonly qr = signal('');
  settings = defaults();
  editing = false;
  private secret = '';
  private request?: AbortController;
  private timeout?: number;

  login(input: HTMLInputElement) {
    this.secret = input.value;
    input.value = '';
    void this.run({ action: 'list' });
  }
  @HostListener('window:pagehide')
  logout() {
    this.request?.abort();
    this.secret = '';
    clearTimeout(this.timeout);
    this.state.set(null);
    this.notice.set('');
    this.pickOrganization('');
    this.busy.set(false);
  }
  ngOnDestroy() {
    this.logout();
  }
  pickOrganization(id: string) {
    this.organization.set(id);
    this.select(this.units()[0]);
  }
  select(unit?: Unit) {
    this.selected.set(unit?.id ?? '');
    this.qr.set('');
    if (unit) {
      const url = this.origin + '/atendimento/recepcao/' + unit.id;
      void import('qrcode')
        .then((qr) => qr.default.toDataURL(url, { width: 720, margin: 4 }))
        .then((src) => {
          if (this.selected() === unit.id) this.qr.set(src);
        })
        .catch(() => undefined);
    }
    this.editing = false;
    this.settings = unit ? { ...unit.settings } : defaults();
  }
  changeDay(day: number) {
    this.settings.days ^= 1 << day;
  }
  hasDay(day: number) {
    return Boolean(this.settings.days & (1 << day));
  }
  save() {
    const settings = { ...this.settings };
    for (const key of ['opens', 'closes'] as const) {
      if (settings[key].length === 5) settings[key] += ':00';
    }
    void this.run({
      action: this.current() ? 'update' : 'createUnit',
      organization: this.organization(),
      unit: this.selected(),
      settings,
    });
  }
  pause(unit: Unit) {
    void this.run({
      action: 'update',
      unit: unit.id,
      settings: { ...unit.settings, paused: !unit.settings.paused },
    });
  }
  hideKey() {
    this.state.update((s) => (s ? { ...s, issuedKey: null } : null));
  }
  async run(command: Command) {
    if (this.busy()) return;
    this.busy.set(true);
    this.notice.set('');
    this.hideKey();
    const controller = (this.request = new AbortController());
    const expiry = window.setTimeout(() => controller.abort(), 12000);
    try {
      const response = await fetch(resolveConfiguredApiBaseUrl() + '/api/atendimento/admin', {
        method: 'POST',
        headers: { 'Content-Type': 'application/json', 'X-Desk-Admin': this.secret },
        body: JSON.stringify(command),
        cache: 'no-store',
        signal: controller.signal,
      });
      if (response.status === 401) {
        this.logout();
        this.notice.set('Chave inválida ou acesso não autorizado.');
        return;
      }
      if (!response.ok) {
        this.notice.set(
          response.status === 429
            ? 'Muitas tentativas. Aguarde um minuto.'
            : ((await response.json()).error ?? 'Não foi possível concluir. Confira os campos.'),
        );
        return;
      }
      const data: Dashboard = await response.json();
      if (controller.signal.aborted) return;
      this.state.set(data);
      if (!this.organization() || command.action === 'createOrg')
        this.pickOrganization(data.organizations.at(-1)?.id ?? '');
      else if (command.action === 'createUnit') this.select(this.units().at(-1));
      else this.select(this.current());
      clearTimeout(this.timeout);
      this.timeout = window.setTimeout(() => this.logout(), 15 * 60 * 1000);
      if (command.action !== 'list') this.notice.set('Alteração salva.');
    } catch {
      if (this.secret)
        this.notice.set('Falha ao acessar a administração. Atualize os dados antes de repetir.');
    } finally {
      clearTimeout(expiry);
      if (controller === this.request) this.busy.set(false);
    }
  }
}
