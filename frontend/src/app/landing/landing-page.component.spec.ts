import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { routes } from '../app.routes';
import { ShellStatusService } from '../config/shell-status.service';
import { LandingPageComponent } from './landing-page.component';

describe('LandingPageComponent', () => {
  afterEach(() => jest.restoreAllMocks());

  const render = async () => {
    await TestBed.configureTestingModule({
      imports: [LandingPageComponent],
      providers: [provideRouter(routes)],
    }).compileComponents();
    TestBed.inject(ShellStatusService).apiHealth.set('offline');
    const fixture = TestBed.createComponent(LandingPageComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    return {
      fixture,
      el,
      byId: <T extends HTMLElement>(id: string) => el.querySelector<T>(`[data-testid="${id}"]`)!,
    };
  };

  it('presents the site as support for serving deaf people, with its limits and credits', async () => {
    const { el, byId } = await render();
    expect(el.querySelector('h1')?.textContent).toBe('Libras e português na mesma conversa');
    expect(byId('landing-start-conversation').getAttribute('href')).toBe(
      '/translator?mode=sign-to-text&conversation=1',
    );
    expect(byId('landing-team-entry').getAttribute('href')).toBe('/conta');
    expect(byId('landing-visitor-entry').getAttribute('href')).toBe('/convite');
    expect(byId('landing-offline-badge').textContent).toContain('O Tradutor está sem conexão');

    const limits = el.querySelector('#limites')?.textContent;
    expect(limits).toContain('167 frases');
    expect(limits).toContain('numa lista de 10.940');
    expect(limits).toContain('podem ser soletrados com a mão');
    expect(limits).toContain('Não lê números compridos');
    expect(limits).toContain('Não entende conversa livre em Libras');
    expect(limits).toContain('Não substitui o intérprete');
    for (const source of [
      'LIBRAS-EQT-UECE',
      'MINDS-Libras',
      'Synae',
      'SignEdu',
      'VLibras',
      'GPL-3.0',
      'CC BY-NC',
    ]) {
      expect(byId('landing-credits').textContent).toContain(source);
    }
  });

  it('plays the chosen phrase only after a click and recovers from a failed video', async () => {
    const play = jest.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
    const load = jest.spyOn(HTMLMediaElement.prototype, 'load').mockReturnValue(undefined);
    const { fixture, el, byId } = await render();
    const video = byId<HTMLVideoElement>('landing-demo-video');
    expect(play).not.toHaveBeenCalled();
    expect(video.controls).toBe(false);

    const phrase = [...el.querySelectorAll<HTMLButtonElement>('.phrase')].at(-1)!;
    phrase.click();
    expect(phrase.getAttribute('aria-pressed')).toBe('true');
    expect(video.getAttribute('src')).toContain('seu-documento-esta-pronto.webm');
    expect(video.querySelector('track')?.getAttribute('src')).toContain(
      'seu-documento-esta-pronto.vtt',
    );
    expect(video.controls).toBe(true);
    expect(play).toHaveBeenCalledTimes(1);

    video.dispatchEvent(new Event('error'));
    fixture.detectChanges();
    expect(byId('landing-video-error')).not.toBeNull();
    byId<HTMLButtonElement>('landing-video-retry-btn').click();
    expect(load).toHaveBeenCalledTimes(1);
    expect(byId('landing-video-error')).toBeNull();
  });
});
