import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { routes } from '../app.routes';
import { ShellStatusService } from '../config/shell-status.service';
import { LandingPageComponent } from './landing-page.component';

describe('LandingPageComponent', () => {
  afterEach(() => jest.restoreAllMocks());

  it('offers one direct translator route and an optional offline example', async () => {
    const play = jest.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
    const pause = jest.spyOn(HTMLMediaElement.prototype, 'pause').mockReturnValue(undefined);
    await TestBed.configureTestingModule({
      imports: [LandingPageComponent],
      providers: [provideRouter(routes)],
    }).compileComponents();

    TestBed.inject(ShellStatusService).apiHealth.set('offline');
    const fixture = TestBed.createComponent(LandingPageComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const byId = <T extends HTMLElement>(id: string) =>
      el.querySelector<T>(`[data-testid="${id}"]`)!;
    expect(el.querySelector('main#main-content')).not.toBeNull();
    expect(byId('landing-offline-badge').textContent).toContain('O serviço está offline');
    expect(byId<HTMLDetailsElement>('landing-demo-journey').open).toBe(false);
    expect(byId('landing-demo-video')).toBeNull();
    const navigate = jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    byId<HTMLButtonElement>('landing-cta-translator').click();
    expect(navigate).toHaveBeenCalledWith(['/translator'], {
      queryParams: { mode: 'sign-to-text' },
    });

    const panel = byId<HTMLDetailsElement>('landing-demo-journey');
    panel.open = true;
    byId<HTMLButtonElement>('landing-play-video-btn').click();
    fixture.detectChanges();
    const video = byId<HTMLVideoElement>('landing-demo-video');
    expect(video.getAttribute('src')).toContain('ola-onde-fica-o-banheiro.webm');
    expect(video.querySelector('track')?.getAttribute('src')).toContain(
      'ola-onde-fica-o-banheiro.vtt',
    );
    expect(play).toHaveBeenCalledTimes(1);
    panel.open = false;
    panel.dispatchEvent(new Event('toggle'));
    fixture.detectChanges();
    expect(pause).toHaveBeenCalled();
    expect(byId('landing-demo-video')).toBeNull();

    const select = byId<HTMLSelectElement>('landing-phrase-select');
    select.value = 'Quero água, por favor';
    select.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    byId<HTMLButtonElement>('landing-select-sign-btn').click();
    expect(navigate).toHaveBeenCalledWith(['/training'], {
      queryParams: { tab: 'tutor', concept: 'NOUN_WATER' },
    });
  });
});
