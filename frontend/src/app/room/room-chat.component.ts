import { ChangeDetectionStrategy, Component, input, model, output } from '@angular/core';
import { RoomChatMessage } from './room.contracts';
import { RoomVoice } from './room-voice';
import { SigningProgress } from './signing-progress';

/** Where this person writes or speaks, what became of it, and what both said. */
@Component({
  selector: 'sb-room-chat',
  standalone: true,
  templateUrl: './room-chat.component.html',
  styleUrl: './room-chat.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class RoomChatComponent {
  readonly voice = input.required<RoomVoice>();
  readonly progress = input.required<SigningProgress>();
  readonly messages = input.required<readonly RoomChatMessage[]>();
  /** Connection of the person on this device. */
  readonly self = input.required<string | null>();
  readonly connected = input.required<boolean>();
  readonly sending = input.required<boolean>();
  readonly canSpeak = input.required<boolean>();
  readonly lgpdPrivacyMode = input.required<boolean>();
  readonly draft = model.required<string>();
  readonly written = output<Event>();
  readonly shortcut = output<string>();

  protected readonly shortcuts = [
    { id: 'repeat', text: 'Pode repetir?' },
    { id: 'slower', text: 'Mais devagar' },
    { id: 'not-understood', text: 'Não entendi' },
  ];
}
