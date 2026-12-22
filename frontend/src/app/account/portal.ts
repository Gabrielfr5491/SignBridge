import { ChangeDetectionStrategy, Component, OnDestroy, inject, signal } from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { Cloud } from './cloud';
import { topics } from '../atendimento/live-topics';
import { IconComponent } from '../atendimento/shared';
import { WorkspaceHeadingComponent } from '../workspace-heading';

interface Company {
  id: string;
  title: string;
  manager: boolean;
  enabled: boolean;
}
interface Home {
  companies: Company[];
  slots: Record<string, string>;
  admin: boolean;
}
interface Ticket {
  id: string;
  unit: string;
  room: string | null;
  topic: string;
  started: string | null;
  created: string;
}
interface Board {
  units: (Company & { topic: string })[];
  team: { id: string; manager: boolean; online: boolean; email: string | null }[];
  tickets: Ticket[];
  report: { total: number; minutes: number };
  days: { day: string; total: number }[];
}
interface Visit {
  unit: string;
  company: string;
  topic: string;
  room?: string;
}
const tutor = 'signbridge-tutor-progress-v1',
  prefs = 'signbridge.accessibility.v1';

@Component({
  standalone: true,
  selector: 'sb-portal',
  imports: [RouterLink, IconComponent, WorkspaceHeadingComponent],
  changeDetection: ChangeDetectionStrategy.OnPush,
  templateUrl: './portal.html',
  styleUrl: './portal.scss',
})
export class PortalComponent implements OnDestroy {
  readonly cloud = inject(Cloud);
  readonly topics = topics;
  readonly route = inject(ActivatedRoute).snapshot;
  readonly unit = this.route.paramMap.get('unit');
  readonly receipt = signal(this.route.fragment ?? '');
  readonly visitor = signal<Visit | null>(null);
  readonly register = signal(false);
  // This is the person's destination preference, not an authorization role.
  // Organization permissions still come exclusively from the authenticated API.
  readonly accountPurpose = signal<'team' | 'personal'>(
    this.route.queryParamMap.get('purpose') === 'personal' ? 'personal' : 'team',
  );
  readonly passwordVisible = signal(false);

  selectPurpose(purpose: 'team' | 'personal'): void {
    if (this.busy()) return;
    this.accountPurpose.set(purpose);
  }

  toggleRegister(password: HTMLInputElement): void {
    this.register.update((value) => !value);
    this.passwordVisible.set(false);
    password.value = '';
    this.note.set('');
  }

  readonly accountHelp = signal<'recover' | 'resend' | null>(null);
  readonly resetting = signal(false);
  private recoveryToken: string | null = null;
  readonly busy = signal(false);
  readonly note = signal('');
  readonly home = signal<Home | null>(null);
  readonly board = signal<Board | null>(null);
  readonly org = signal<Company | null>(null);
  readonly companies = signal<Company[]>([]);
  readonly qr = signal('');
  readonly link = signal('');
  readonly available = signal(false);
  readonly favorites = signal<string[]>([]);
  private favoritesLoaded = false;
  private interval?: number;
  private alive = true;
  private polling = false;
  private pulse = 0;
  constructor() {
    if (!this.cloud.configured) return;
    if (this.unit) void this.run(() => this.refresh());
    else void this.openAccount();
    this.interval = window.setInterval(() => void this.poll(), 10000);
  }
  ngOnDestroy() {
    this.alive = false;
    clearInterval(this.interval);
  }
  async run(action: () => Promise<void>) {
    if (this.busy()) return;
    this.busy.set(true);
    this.note.set('');
    try {
      await action();
    } catch {
      this.note.set(
        this.unit
          ? 'Fila indisponível. Confira o código ou tente novamente.'
          : this.cloud.session()
            ? 'Não foi possível concluir. Confira os dados e atualize o painel.'
            : 'Confira seu e-mail, a senha e a confirmação da conta. Tente novamente.',
      );
    } finally {
      this.busy.set(false);
    }
  }
  async poll() {
    if (this.busy() || this.polling || (!this.org() && !this.unit)) return;
    this.polling = true;
    try {
      if (this.unit) await this.loadVisit();
      else {
        if (this.available() && Date.now() - this.pulse > 40000) await this.presence(true);
        await this.loadBoard();
      }
    } catch {
      this.note.set('Atualização interrompida. Tente novamente.');
    } finally {
      this.polling = false;
    }
  }
  async login(email: string, password: HTMLInputElement) {
    await this.run(async () => {
      const pass = password.value;
      password.value = '';
      this.passwordVisible.set(false);
      if (await this.cloud.login(email, pass, this.register())) await this.refresh();
      else {
        this.register.set(false);
        this.note.set('Confira seu e-mail para confirmar a conta e depois entre aqui.');
      }
    });
  }
  logout() {
    this.select(null);
    this.home.set(null);
    this.companies.set([]);
    this.favorites.set([]);
    this.favoritesLoaded = false;
    this.note.set('');
    void this.cloud
      .logout()
      .catch(() =>
        this.note.set('Sessão removida nesta aba. Não foi possível confirmar a saída no servidor.'),
      );
  }
  private async openAccount() {
    const url = new URL(window.location.href);
    const code = url.searchParams.get('code');
    const hash = new URLSearchParams(url.hash.slice(1));
    const invalid = url.searchParams.has('error') || hash.has('error');
    if (code || hash.has('access_token') || invalid)
      history.replaceState(history.state, '', url.pathname);
    if (code) {
      await this.run(async () => {
        try {
          this.recoveryToken = await this.cloud.exchangeRecovery(code);
          this.resetting.set(true);
        } catch {
          this.accountHelp.set('recover');
          this.note.set('O link não pôde ser usado. Peça outro e abra-o neste mesmo navegador.');
        }
      });
    } else if (invalid) {
      this.note.set('O link expirou ou já foi usado. Solicite outro na tela de entrada.');
    } else if (this.cloud.session()) {
      await this.run(() => this.refresh());
    }
  }

  showAccountHelp(mode: 'recover' | 'resend' | null) {
    this.accountHelp.set(mode);
    this.register.set(false);
    this.passwordVisible.set(false);
    this.note.set('');
  }

  sendAccountHelp(email: string) {
    const mode = this.accountHelp();
    if (!mode) return;
    const sent =
      mode === 'recover'
        ? 'Se houver uma conta para esse e-mail, abra o link recebido neste mesmo navegador.'
        : 'Se houver uma conta aguardando confirmação, você receberá um e-mail. Confira também o spam.';
    void this.run(async () => {
      try {
        if (mode === 'recover') await this.cloud.requestRecovery(email);
        else await this.cloud.resendConfirmation(email);
        this.note.set(sent);
      } catch (error) {
        const status = error instanceof Error ? error.message : '';
        this.note.set(
          status === '429'
            ? 'Aguarde um pouco antes de pedir outro e-mail.'
            : ['400', '404', '422'].includes(status)
              ? sent
              : 'Não foi possível solicitar o e-mail agora. Tente novamente.',
        );
      }
    });
  }

  saveNewPassword(password: HTMLInputElement, repeat: HTMLInputElement) {
    const token = this.recoveryToken;
    if (!token) return;
    if (password.value !== repeat.value) {
      this.note.set('As senhas não coincidem.');
      repeat.focus();
      return;
    }
    void this.run(async () => {
      try {
        await this.cloud.updateRecoveredPassword(password.value, token);
        this.recoveryToken = null;
        this.resetting.set(false);
        this.accountHelp.set(null);
        if (this.cloud.session()) this.logout();
        this.note.set('Senha atualizada. Entre com a nova senha.');
      } catch (error) {
        if (error instanceof Error && ['401', '403'].includes(error.message)) {
          this.recoveryToken = null;
          this.resetting.set(false);
          this.accountHelp.set('recover');
        }
        this.note.set(
          'Não foi possível atualizar a senha. Confira os dados ou solicite outro link.',
        );
      }
    });
  }

  async refresh() {
    if (this.unit) return this.loadVisit();
    const home = await this.cloud.account<Home>('home');
    this.home.set(home);
    if (!this.favoritesLoaded && home.slots['settings']) {
      const copy = await this.cloud.account<{ favorites: string[] } | null>('read', {
        slot: 'settings',
      });
      this.favorites.set(copy?.favorites ?? []);
    }
    this.favoritesLoaded = true;
    if (home.admin) this.companies.set(await this.cloud.account<Company[]>('admin'));
    if (this.org()) {
      this.select(home.companies.find((c) => c.id === this.org()?.id) ?? null);
      await this.loadBoard();
    }
  }
  select(org: Company | null) {
    this.org.set(org);
    this.board.set(null);
    this.link.set('');
    this.qr.set('');
    this.available.set(false);
  }
  choose(org: Company | null) {
    void this.run(async () => {
      this.select(org);
      await this.loadBoard();
    });
  }
  async loadBoard() {
    const org = this.org();
    if (!org) return;
    const board = await this.cloud.account<Board>('board', { org: org.id });
    if (this.org() === org && this.alive) this.board.set(board);
  }
  action(op: string, args: object = {}) {
    void this.run(async () => {
      const result = await this.cloud.account<string>(op, { org: this.org()?.id, ...args });
      if (op === 'create' || op === 'company_status') {
        await this.refresh();
        if (op === 'create')
          this.select(this.home()?.companies.find((c) => c.id === result) ?? null);
      }
      if (op === 'delete') await this.refresh();
      if (op === 'unit_status') {
        this.link.set('');
        this.qr.set('');
      }
      await this.loadBoard();
      this.note.set(
        op === 'claim' ? 'Chamada assumida. Abra a sala abaixo.' : 'Alteração confirmada.',
      );
    });
  }
  async presence(available: boolean) {
    const org = this.org();
    await this.cloud.account('presence', { org: org?.id, available });
    if (org === this.org()) {
      this.available.set(available);
      this.pulse = Date.now();
    }
  }
  togglePresence() {
    void this.run(async () => {
      await this.presence(!this.available());
      await this.loadBoard();
    });
  }
  showQR(id: string) {
    void this.run(async () => {
      const link = location.origin + '/fila/' + id;
      this.link.set(link);
      this.qr.set('');
      this.qr.set(
        await import('qrcode').then((q) => q.default.toDataURL(link, { width: 240, margin: 4 })),
      );
    });
  }
  roomLink(room: string, topic: string, staff: boolean) {
    return (
      '/demonstracao/ao-vivo?cenario=' +
      encodeURIComponent(topic) +
      '&papel=' +
      (staff ? 'equipe' : 'visitante') +
      '#sb-' +
      room.replaceAll('-', '')
    );
  }
  async loadVisit() {
    const code = this.receipt() || this.unit;
    if (!code) return;
    const info = await this.cloud.visit<Visit | null>(this.receipt() ? 'status' : 'unit', code);
    if (code === (this.receipt() || this.unit)) this.visitor.set(info);
  }
  queue(cancel = false) {
    void this.run(async () => {
      if (!this.unit) return;
      if (cancel) {
        if (!(await this.cloud.visit<boolean>('cancel', this.receipt()))) {
          await this.loadVisit();
          return;
        }
        this.receipt.set('');
      } else this.receipt.set(await this.cloud.visit<string>('request', this.unit));
      history.replaceState(
        history.state,
        '',
        location.pathname + (this.receipt() ? '#' + this.receipt() : ''),
      );
      this.visitor.set(null);
      await this.loadVisit();
    });
  }
  count(b: Board, active: boolean) {
    return b.tickets.filter((t) => !!t.started === active).length;
  }
  online(b: Board) {
    return b.team.filter((t) => t.online).length;
  }
  time(iso: string) {
    return new Date(iso).toLocaleString('pt-BR', { dateStyle: 'short', timeStyle: 'short' });
  }
  title(id: string) {
    return topics.find((t) => t.id === id)?.title ?? 'Preferências e tutor';
  }
  addFavorite(el: HTMLInputElement) {
    const text = el.value.trim();
    if (text && this.favorites().length < 30)
      this.favorites.update((v) => [...new Set([...v, text])]);
    el.value = '';
  }
  removeFavorite(text: string) {
    this.favorites.update((v) => v.filter((x) => x !== text));
  }
  sync(restore: boolean) {
    void this.run(async () => {
      if (restore) {
        const data = await this.cloud.account<{
          prefs: string | null;
          tutor: string | null;
          favorites: string[];
        } | null>('read', { slot: 'settings' });
        if (!data) {
          this.note.set('Nenhuma cópia encontrada.');
          return;
        }
        if (data.prefs) localStorage.setItem(prefs, data.prefs);
        if (data.tutor) localStorage.setItem(tutor, data.tutor);
        this.favorites.set(data.favorites);
        this.note.set('Cópia restaurada. Recarregue para aplicar a acessibilidade.');
      } else {
        await this.cloud.account('save', {
          slot: 'settings',
          consent: true,
          data: {
            prefs: localStorage.getItem(prefs),
            tutor: localStorage.getItem(tutor),
            favorites: this.favorites(),
          },
        });
        await this.refresh();
        this.note.set('Cópia salva na sua conta.');
      }
    });
  }
  refreshNow() {
    void this.run(() => this.refresh());
  }
}
