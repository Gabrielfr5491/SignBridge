import {
  ChangeDetectionStrategy,
  Component,
  ElementRef,
  HostListener,
  OnDestroy,
  computed,
  effect,
  inject,
  signal,
  viewChild,
} from '@angular/core';
import { ActivatedRoute, RouterLink } from '@angular/router';
import { resolveConfiguredApiBaseUrl } from '../config/api-base-url';
import { BilingualRoomService } from '../room/bilingual-room.service';
import { phraseBank } from './phrase-bank';
import { PhraseReaderComponent } from './phrase-reader';
import { Cloud } from '../account/cloud';
import { topics } from './live-topics';
import { WorkspaceHeadingComponent } from '../workspace-heading';

@Component({
  selector: 'sb-live',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  imports: [RouterLink, PhraseReaderComponent, WorkspaceHeadingComponent],
  providers: [BilingualRoomService],
  templateUrl: './live.html',
  styleUrl: './live.scss',
})
export class LiveComponent implements OnDestroy {
  readonly cloud = inject(Cloud);
  readonly favorites = signal<string[]>([]);
  async loadFavorites() {
    try {
      const data = await this.cloud.account<{ favorites: string[] } | null>('read', {
        slot: 'settings',
      });
      if (!this.ended()) {
        this.favorites.set(data?.favorites ?? []);
        this.notice.set(
          data?.favorites?.length ? 'Favoritas disponíveis abaixo.' : 'Nenhuma favorita salva.',
        );
      }
    } catch {
      this.notice.set('Não foi possível acessar as favoritas.');
    }
  }
  readonly room = inject(BilingualRoomService);
  private readonly route = inject(ActivatedRoute).snapshot;
  readonly topics = topics;
  readonly topic = signal(
    topics.find((t) => t.id === this.route.queryParamMap.get('cenario')) ?? topics[0],
  );
  readonly invited = !!this.route.fragment;
  private readonly code =
    this.route.fragment ??
    'sb-' +
      Array.from(crypto.getRandomValues(new Uint8Array(16)), (v) =>
        v.toString(16).padStart(2, '0'),
      ).join('');
  readonly invalid = !/^sb-[0-9a-f]{32}$/.test(this.code);
  readonly staff = signal(this.route.queryParamMap.get('papel') === 'equipe');
  readonly invite = computed(
    () =>
      location.origin +
      '/demonstracao/ao-vivo?cenario=' +
      this.topic().id +
      '&papel=' +
      (this.staff() ? 'visitante' : 'equipe') +
      '#' +
      this.code,
  );
  readonly qr = signal('');
  readonly busy = signal(false);
  readonly joined = signal(false);
  readonly pending = signal(false);
  readonly sending = signal(false);
  readonly draft = signal('');
  readonly notice = signal('');
  readonly active = signal(false);
  readonly delayed = signal(false);
  readonly ended = signal(false);
  readonly peer = computed(() =>
    this.room.participants().find((p) => p.connectionId !== this.room.selfConnectionId()),
  );
  readonly connected = computed(() => this.room.connectionStatus() === 'connected');
  readonly paired = computed(
    () =>
      this.joined() && this.connected() && this.room.participants().length === 2 && !!this.peer(),
  );
  readonly privateCamera = signal(false);
  readonly bank = computed(() => phraseBank(this.topic()));
  readonly prompts = computed(() => (this.staff() ? this.topic().staff : this.topic().visitor));
  private readonly local = viewChild<ElementRef<HTMLVideoElement>>('local');
  private readonly remote = viewChild<ElementRef<HTMLVideoElement>>('remote');
  private readonly log = viewChild<ElementRef<HTMLElement>>('log');
  private stream?: MediaStream;
  private attempt = 0;
  private partner = '';
  constructor() {
    effect((cleanup) => {
      this.delayed.set(false);
      if (!this.active() || this.room.hasRemoteVideo()) return;
      const timer = setTimeout(() => this.delayed.set(true), 15000);
      cleanup(() => clearTimeout(timer));
    });
    effect(() => {
      const peer = this.peer();
      if (!this.joined()) return;
      if (this.connected() && peer && !this.partner) this.partner = peer.connectionId;
      if (this.partner && this.connected() && this.partner !== peer?.connectionId) {
        this.finish('A outra pessoa saiu. A sala foi encerrada.');
        return;
      }
      if (!this.connected() && (this.active() || this.pending())) this.stop();
      if (this.room.webrtcState() === 'degraded-subtitles-only' && this.active()) {
        this.stop();
        this.notice.set(
          'O vídeo foi interrompido. Usem o chat ou liguem as duas câmeras novamente.',
        );
      }
    });
    effect(() => {
      if (this.room.chatMessages().length)
        requestAnimationFrame(() => {
          const el = this.log()?.nativeElement;
          if (el) el.scrollTop = el.scrollHeight;
        });
    });
  }
  selectTopic(id: string) {
    const topic = this.topics.find((item) => item.id === id);
    if (topic && !this.invited && !this.busy()) this.topic.set(topic);
  }
  async join() {
    if (this.invalid || this.busy() || this.joined() || this.ended()) return;
    this.busy.set(true);
    this.notice.set('');
    try {
      await this.room.joinRoom(
        resolveConfiguredApiBaseUrl(),
        this.code,
        this.staff() ? 'Atendente' : 'Visitante',
        'LIBRAS-BR',
      );
      if (this.ended()) return;
      this.joined.set(true);
      if (!this.invited) {
        const url = await import('qrcode')
          .then((q) => q.default.toDataURL(this.invite(), { width: 252, margin: 4 }))
          .catch(() => '');
        if (!this.ended()) this.qr.set(url);
      }
    } catch {
      if (!this.ended())
        this.notice.set('Não foi possível entrar. Confira a conexão e se a sala já está cheia.');
    } finally {
      this.busy.set(false);
    }
  }
  async copy() {
    try {
      await navigator.clipboard.writeText(this.invite());
      this.notice.set('Link copiado.');
    } catch {
      this.notice.set('Selecione o link abaixo e copie manualmente.');
    }
  }
  async start() {
    if (this.privateCamera() || !this.paired() || this.pending() || this.active()) return;
    const attempt = ++this.attempt;
    this.pending.set(true);
    this.notice.set('');
    try {
      const stream = await navigator.mediaDevices.getUserMedia({
        video: { facingMode: 'user', width: { ideal: 1280 }, height: { ideal: 720 } },
        audio: false,
      });
      if (attempt !== this.attempt || !this.paired()) {
        stream.getTracks().forEach((t) => t.stop());
        return;
      }
      this.stream = stream;
      const local = this.local()?.nativeElement;
      const remote = this.remote()?.nativeElement;
      if (!local || !remote) throw new Error('video');
      local.srcObject = stream;
      stream.getVideoTracks()[0]?.addEventListener(
        'ended',
        () => {
          if (this.attempt === attempt) this.stop();
        },
        { once: true },
      );
      this.active.set(true);
      await this.room.startWebRtcCall(this.peer()?.connectionId ?? null, stream, remote);
    } catch {
      if (attempt === this.attempt) {
        this.stop();
        this.notice.set(
          'Não foi possível abrir o vídeo. Confira a permissão da câmera ou continue por texto.',
        );
      }
    } finally {
      if (attempt === this.attempt) this.pending.set(false);
    }
  }
  stop() {
    ++this.attempt;
    this.stream?.getTracks().forEach((t) => t.stop());
    this.stream = undefined;
    const local = this.local()?.nativeElement;
    if (local) local.srcObject = null;
    this.room.stopWebRtcVideo();
    this.active.set(false);
    this.pending.set(false);
  }
  private readonly editor = viewChild<ElementRef<HTMLTextAreaElement>>('input');
  reviewPhrase(text: string) {
    if (this.paired() && !this.draft().trim() && !this.sending()) {
      this.draft.set(text);
      this.editor()?.nativeElement.focus();
    }
  }
  async send() {
    const text = this.draft().trim();
    if (!text || text.length > 500 || this.sending() || !this.paired()) return;
    this.sending.set(true);
    this.notice.set('');
    try {
      await this.room.sendRoomMessage(text);
      if (this.draft().trim() === text) this.draft.set('');
    } catch {
      if (!this.ended())
        this.notice.set('Envio não confirmado. Confira o histórico antes de repetir.');
    } finally {
      this.sending.set(false);
    }
  }
  finish(message = 'Atendimento encerrado.') {
    if (this.ended()) return;
    this.ended.set(true);
    this.joined.set(false);
    this.stop();
    this.draft.set('');
    this.qr.set('');
    this.notice.set(message);
    void this.room.disconnect();
  }
  @HostListener('window:pagehide')
  ngOnDestroy() {
    this.finish();
  }
}
