import {
  ChangeDetectionStrategy,
  Component,
  computed,
  effect,
  ElementRef,
  input,
  output,
  signal,
  viewChild,
} from '@angular/core';
import { ReadSign, SignReading, SignSuggestion } from '../transport/sign-reading';

const FEW_OPTIONS = 4;
/** Searching at every letter would only make the list jump. */
const TYPING_PAUSE_MS = 250;
/** What somebody can spell, as the server checks it. */
const SPELLED = /^[\p{L}\d][\p{L}\d .'-]{0,39}$/u;

/**
 * The signs the camera read one by one, in the order they were made. Each doubt is a question that waits: the person
 * can go on signing and answer later, and can change any sign at any time.
 */
@Component({
  selector: 'sb-read-signs',
  standalone: true,
  templateUrl: './read-signs.component.html',
  styleUrl: './read-signs.component.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class ReadSignsComponent {
  readonly signs = input.required<readonly ReadSign[]>();
  /** Where to look for a sign by its name. */
  readonly reading = input.required<SignReading>();
  readonly language = input('pt-BR');

  readonly chosen = output<{ sign: ReadSign; option: SignSuggestion }>();
  readonly removed = output<ReadSign>();

  /** The sign the person touched. Without one, the first question waits for an answer. */
  private readonly touched = signal<number | null>(null);
  readonly current = computed(() => {
    const signs = this.signs();
    return (
      signs.find((sign) => sign.id === this.touched()) ?? signs.find((sign) => !sign.chosen) ?? null
    );
  });
  readonly waiting = computed(() => this.signs().filter((sign) => !sign.chosen).length);

  private readonly expanded = signal<number | null>(null);
  readonly typed = signal('');
  private readonly found = signal<readonly SignSuggestion[] | null>(null);
  /** The typed word itself, for a name or another word that has no sign. */
  readonly written = computed((): SignSuggestion | null => {
    const text = this.typed().trim().replace(/\s+/g, ' ');
    return SPELLED.test(text) ? { gloss: `“${text}”`, text, spelled: true } : null;
  });
  readonly options = computed(() => {
    const sign = this.current();
    if (!sign) return [];
    const others = sign.options.filter((option) => option.gloss !== sign.chosen?.gloss);
    const signs =
      this.found() ?? (this.expanded() === sign.id ? others : others.slice(0, FEW_OPTIONS));
    const written = this.written();
    if (!written) return signs;
    return sign.spelled ? [written, ...signs] : [...signs, written];
  });
  readonly hasMore = computed(() => {
    const sign = this.current();
    return (
      !!sign &&
      !this.found() &&
      this.expanded() !== sign.id &&
      sign.options.filter((option) => option.gloss !== sign.chosen?.gloss).length > FEW_OPTIONS
    );
  });

  private readonly question = viewChild<ElementRef<HTMLElement>>('question');
  private searchTimer: ReturnType<typeof setTimeout> | undefined;
  private searches = 0;

  constructor() {
    // On a phone the camera fills the screen, and the person is not touching it when the question appears.
    effect(() => {
      if (this.current()) this.question()?.nativeElement.scrollIntoView?.({ block: 'nearest' });
    });
  }

  touch(sign: ReadSign): void {
    this.clearSearch();
    this.touched.update((id) => (id === sign.id && sign.chosen ? null : sign.id));
  }

  choose(option: SignSuggestion): void {
    const sign = this.current();
    if (!sign) return;
    this.close();
    this.chosen.emit({ sign, option });
  }

  /** Whoever writes the word they spelled expects Enter to take it. */
  enter(): void {
    const written = this.written();
    if (this.current()?.spelled && written) this.choose(written);
  }

  remove(): void {
    const sign = this.current();
    if (!sign) return;
    this.close();
    this.removed.emit(sign);
  }

  showMore(): void {
    this.expanded.set(this.current()?.id ?? null);
  }

  search(event: Event): void {
    const typed = (event.target as HTMLInputElement).value;
    this.typed.set(typed);
    clearTimeout(this.searchTimer);
    const search = ++this.searches;
    if (!typed.trim()) {
      this.found.set(null);
      return;
    }
    this.searchTimer = setTimeout(async () => {
      const found = await this.reading().findSigns(typed, this.language());
      if (search === this.searches) this.found.set(found);
    }, TYPING_PAUSE_MS);
  }

  private close(): void {
    this.touched.set(null);
    this.expanded.set(null);
    this.clearSearch();
  }

  private clearSearch(): void {
    clearTimeout(this.searchTimer);
    this.searches++;
    this.typed.set('');
    this.found.set(null);
  }
}
