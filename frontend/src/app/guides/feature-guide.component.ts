import { ChangeDetectionStrategy, Component, computed, input, signal } from '@angular/core';

const GUIDE_CONTENT = {
  demo: {
    title: 'Como usar a demonstração',
    slug: 'como-usar-a-demonstracao',
    transcript:
      'Escolha uma frase e toque em reproduzir. O vídeo tem legenda em português e não precisa de câmera.',
  },
  tutor: {
    title: 'Como usar o Tutor',
    slug: 'como-usar-o-tutor',
    transcript:
      'No Tutor, compare a posição da mão com a referência. Na simulação, veja qual dedo ajustar.',
  },
} as const;

@Component({
  selector: 'sb-feature-guide',
  standalone: true,
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <details
      #drawer
      class="sb-drawer"
      [attr.data-testid]="'feature-guide-' + guide()"
      (toggle)="onToggle(drawer.open)"
    >
      <summary class="sb-drawer-summary">{{ content().title }} · Vídeo curto</summary>
      @if (isOpen()) {
        <div class="sb-drawer-body guide-body">
          <p class="guide-note">
            Animação e narração geradas por IA. Este guia explica o site; não ensina a executar um
            sinal.
          </p>
          <video
            controls
            playsinline
            preload="none"
            [poster]="asset() + '.jpg'"
            [attr.aria-label]="content().title"
            (error)="hasError.set(true)"
          >
            <source [src]="asset() + '.webm'" type="video/webm" />
            <source [src]="asset() + '.mp4'" type="video/mp4" (error)="hasError.set(true)" />
            <track
              kind="captions"
              srclang="pt-BR"
              label="Português"
              [src]="asset() + '.vtt'"
              default
            />
          </video>
          @if (hasError()) {
            <p role="status">O vídeo não carregou. Você pode ler o texto abaixo.</p>
          }
          <p><strong>Texto do vídeo:</strong> {{ content().transcript }}</p>
        </div>
      }
    </details>
  `,
  styles: `
    :host {
      display: block;
      min-width: 0;
    }
    .guide-body {
      display: grid;
      gap: 10px;
    }
    .guide-body p {
      margin: 0;
      color: var(--sb-text-secondary);
      font-size: 0.875rem;
    }
    .guide-body video {
      display: block;
      width: 100%;
      max-width: 600px;
      aspect-ratio: 16 / 9;
      border-radius: var(--sb-radius-sm);
      background: var(--sb-bg-canvas);
    }
  `,
})
export class FeatureGuideComponent {
  readonly guide = input.required<keyof typeof GUIDE_CONTENT>();
  readonly content = computed(() => GUIDE_CONTENT[this.guide()]);
  readonly asset = computed(() => 'assets/videos/guias/' + this.content().slug);
  readonly isOpen = signal(false);
  readonly hasError = signal(false);

  onToggle(open: boolean): void {
    this.hasError.set(false);
    this.isOpen.set(open);
  }
}
