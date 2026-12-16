import { ChangeDetectionStrategy, Component, Injectable, inject, signal } from '@angular/core';

const storageKey = 'signbridge.accessibility.v1';
const themes = [
  { value: 'auto', label: 'Sistema' },
  { value: 'light', label: 'Claro' },
  { value: 'dark', label: 'Escuro' },
] as const;
const sizes = [100, 112, 125, 150, 175, 200];
const switches = [
  { key: 'contrast', label: 'Alto contraste' },
  { key: 'spacing', label: 'Mais espaço entre letras e linhas' },
  { key: 'readable', label: 'Fonte simples (Arial)' },
  { key: 'links', label: 'Sublinhar links' },
  { key: 'motion', label: 'Reduzir animações da interface' },
] as const;
type Theme = (typeof themes)[number]['value'];
type Toggle = (typeof switches)[number]['key'];
type Preferences = { theme: Theme; size: number } & Record<Toggle, boolean>;
const defaults: Preferences = {
  theme: 'auto',
  size: 100,
  contrast: false,
  spacing: false,
  readable: false,
  links: false,
  motion: false,
};

function readPreferences(): Preferences {
  const prefs = { ...defaults };
  try {
    const saved: Partial<Preferences> | null = JSON.parse(
      localStorage.getItem(storageKey) ?? 'null',
    );
    if (saved?.theme && themes.some((t) => t.value === saved.theme)) prefs.theme = saved.theme;
    if (saved?.size && sizes.includes(saved.size)) prefs.size = saved.size;
    for (const { key } of switches) prefs[key] = saved?.[key] === true;
  } catch {
    // Private browsing and malformed storage must not prevent access to the app.
  }
  return prefs;
}

@Injectable({ providedIn: 'root' })
export class AccessibilitySettings {
  readonly preferences = signal(readPreferences());
  readonly temporary = signal(false);

  constructor() {
    this.apply(this.preferences());
  }

  private apply(prefs: Preferences) {
    const root = document.documentElement;
    root.dataset['theme'] = prefs.theme;
    root.style.fontSize = prefs.size === 100 ? '' : prefs.size + '%';
    for (const { key } of switches) root.classList.toggle('a11y-' + key, prefs[key]);
  }

  update(patch: Partial<Preferences>) {
    const prefs = { ...this.preferences(), ...patch };
    this.preferences.set(prefs);
    this.apply(prefs);
    try {
      localStorage.setItem(storageKey, JSON.stringify(prefs));
      this.temporary.set(false);
    } catch {
      this.temporary.set(true);
    }
  }
}

@Component({
  selector: 'sb-accessibility',
  templateUrl: './accessibility.html',
  styleUrl: './accessibility.scss',
  changeDetection: ChangeDetectionStrategy.OnPush,
})
export class AccessibilityComponent {
  readonly opened = signal(false);
  readonly settings = inject(AccessibilitySettings);
  readonly prefs = this.settings.preferences;
  readonly themes = themes;
  readonly switches = switches;
  resize(by: 1 | -1) {
    const size = sizes[sizes.indexOf(this.prefs().size) + by];
    if (size) this.settings.update({ size });
  }
  toggle(key: Toggle) {
    this.settings.update({ [key]: !this.prefs()[key] });
  }
  restore() {
    this.settings.update(defaults);
  }
}
