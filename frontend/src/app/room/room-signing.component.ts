import {
  afterRenderEffect,
  ChangeDetectionStrategy,
  Component,
  computed,
  ElementRef,
  inject,
  input,
  viewChild,
} from '@angular/core';
import { ReadSignsComponent } from '../translation/read-signs.component';
import { BilingualRoomService } from './bilingual-room.service';
import { SENDING_DELAY_MS } from './signed-message';

/**
 * What the camera read of the person's own signs, before it goes to the other person. Whoever signs sees every word that
 * leaves in their name, and has time to stop it.
 */
@Component({
  selector: 'sb-room-signing',
  standalone: true,
  imports: [ReadSignsComponent],
  templateUrl: './room-signing.component.html',
  styleUrl: './room-signing.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoomSigningComponent {
  protected readonly room = inject(BilingualRoomService);
  protected readonly signed = this.room.signed;

  /** The camera is on, and what it sees is being read. */
  readonly live = input.required<boolean>();
  readonly connected = input.required<boolean>();

  protected readonly delay = `${SENDING_DELAY_MS}ms`;
  readonly started = computed(() => !!this.signed.text() || this.signed.signs().length > 0);
  readonly visible = computed(() => this.live() || this.started());
  readonly canSend = computed(
    () => this.connected() && !!this.signed.text() && !this.signed.sending(),
  );

  readonly status = computed(() => {
    if (this.signed.sending()) return 'Enviando…';
    if (this.started()) {
      if (!this.connected()) return 'Sem conexão com a sala. Sua mensagem continua aqui.';
      if (this.signed.failed()) return 'Não foi possível enviar. Sua mensagem continua aqui.';
      if (this.signed.leavesAlone()) {
        return `Vai sozinha em ${SENDING_DELAY_MS / 1000} segundos. Se estiver errada, toque em Apagar.`;
      }
      const waiting = this.signed.unanswered();
      if (!this.signed.text()) return '';
      if (waiting === 1) return 'Falta 1 sinal, que não vai na mensagem se você enviar agora.';
      if (waiting) {
        return `Faltam ${waiting} sinais, que não vão na mensagem se você enviar agora.`;
      }
      return 'Confira a mensagem e toque em Enviar.';
    }
    switch (this.room.readingState()) {
      case 'HANDS_OUT_OF_FRAME':
        return 'Levante as mãos para sinalizar. A câmera precisa ver as mãos e o rosto.';
      case 'DETECTING_SIGN':
        return 'Lendo os sinais…';
      case 'UNRECOGNIZED_SIGN':
        return 'Não reconheci. Repita com calma ou escreva no chat.';
      default:
        return 'Pode sinalizar. Você vê aqui a mensagem antes de ela ir para a outra pessoa.';
    }
  });

  private readonly message = viewChild<ElementRef<HTMLElement>>('message');

  constructor() {
    // The person is far from the screen, looking at the other person, and has to see what is about to be sent.
    afterRenderEffect(() => {
      if (this.signed.text()) this.message()?.nativeElement.scrollIntoView?.({ block: 'nearest' });
    });
  }
}
