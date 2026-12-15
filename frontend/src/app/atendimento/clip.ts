import { ChangeDetectionStrategy, Component, input } from '@angular/core';
@Component({
  selector: 'sb-clip',
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `@if (src(); as url) {
    <video
      #video
      [src]="url"
      controls
      playsinline
      muted
      preload="metadata"
      [attr.aria-label]="'Libras · ' + label()"
      (error)="failed.hidden = false"
    >
      <track kind="captions" srclang="pt-BR" [src]="caption()" />
    </video>
    <button class="secondary" type="button" (click)="play(video)">Ver em Libras · repetir</button>
    <p #failed hidden role="alert">Vídeo indisponível. {{ label() }}</p>
  }`,
  styles: `
    video {
      display: block;
      width: min(100%, 420px);
      aspect-ratio: 4/3;
      object-fit: contain;
      background: #101831;
      border-radius: 12px;
      margin-block: 10px;
    }
    button {
      margin-bottom: 12px;
    }
  `,
})
export class ClipComponent {
  readonly src = input<string>();
  readonly label = input.required<string>();
  caption() {
    return (
      'data:text/vtt;charset=utf-8,' +
      encodeURIComponent('WEBVTT\n\n00:00:00.000 --> 00:10:00.000\n' + this.label() + '\n')
    );
  }
  play(video: HTMLVideoElement) {
    video.currentTime = 0;
    void video.play().catch(() => undefined);
  }
}
