import { TestBed } from '@angular/core/testing';
import { ReadingCreditsComponent } from './reading-credits.component';

describe('ReadingCreditsComponent', () => {
  it('names each source with its authors and links it and its licence', () => {
    const fixture = TestBed.createComponent(ReadingCreditsComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const text = el.textContent!.replace(/\s+/g, ' ').trim();
    expect(text).toContain(
      'Libras Signbank (Quadros, versão 2.0, 2023, UFSC), LSFB (Fink et al., 2021, Universidade de Namur), ' +
        'licença CC BY-NC-SA 4.0; LIBRAS-EQT-UECE (Moraes et al., 2026), ',
    );
    expect(text).toContain('LSE-FS-UVigo (Ruanova Lea et al., 2025, Universidade de Vigo), ');
    expect(text).toContain('ASLNow! (sid220, 2023), licença MIT; ');
    expect(text).toMatch(/VLibrasBD \(Lima et al\., 2025, LAViD-UFPB\), licença CC BY-SA 4\.0\.$/);
    const links = [...el.querySelectorAll('a')].map((link) => link.href);
    expect(links).toHaveLength(17);
    expect(links.every((link) => link.startsWith('https://'))).toBe(true);
  });
});
