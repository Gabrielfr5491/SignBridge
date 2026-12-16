import { AccessibilitySettings } from './accessibility';

describe('AccessibilitySettings', () => {
  const key = 'signbridge.accessibility.v1';
  const root = document.documentElement;
  afterEach(() => {
    jest.restoreAllMocks();
    localStorage.removeItem(key);
    root.removeAttribute('data-theme');
    root.style.fontSize = '';
    for (const name of Array.from(root.classList)) {
      if (name.startsWith('a11y-')) root.classList.remove(name);
    }
  });

  it('ignores malformed data and unrecognized theme, size and switch values', () => {
    localStorage.setItem(key, '{');
    expect(new AccessibilitySettings().preferences().theme).toBe('auto');
    localStorage.setItem(
      key,
      JSON.stringify({ theme: 'unknown', size: -1, contrast: 'true', links: true }),
    );
    const settings = new AccessibilitySettings();
    expect(settings.preferences()).toMatchObject({
      theme: 'auto',
      size: 100,
      contrast: false,
      links: true,
    });
    expect(root.style.fontSize).toBe('');
    expect(root.classList.contains('a11y-contrast')).toBe(false);
    expect(root.classList.contains('a11y-links')).toBe(true);
  });

  it('keeps settings usable in memory when storage is unavailable', () => {
    const blocked = () => {
      throw new DOMException('Blocked', 'SecurityError');
    };
    jest.spyOn(Storage.prototype, 'getItem').mockImplementation(blocked);
    jest.spyOn(Storage.prototype, 'setItem').mockImplementation(blocked);
    const settings = new AccessibilitySettings();
    settings.update({ theme: 'dark', size: 150, contrast: true });
    expect(root.dataset['theme']).toBe('dark');
    expect(root.style.fontSize).toBe('150%');
    expect(root.classList.contains('a11y-contrast')).toBe(true);
    expect(settings.temporary()).toBe(true);
  });
});
