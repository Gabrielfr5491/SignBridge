import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { routes } from '../app.routes';
import { ShellStatusService } from '../config/shell-status.service';
import { LandingPageComponent } from './landing-page.component';

describe('LandingPageComponent', () => {
  let getContextSpy: jest.SpyInstance;
  let playSpy: jest.SpyInstance;

  beforeEach(() => {
    playSpy = jest.spyOn(HTMLMediaElement.prototype, 'play').mockResolvedValue(undefined);
    getContextSpy = jest
      .spyOn(HTMLCanvasElement.prototype, 'getContext')
      .mockImplementation(() => null);
  });

  afterEach(() => {
    getContextSpy.mockRestore();
    playSpy.mockRestore();
  });

  it('runs the 3-step offline journey (video -> tutor sign -> simulated correction) with no API', async () => {
    await TestBed.configureTestingModule({
      imports: [LandingPageComponent],
      providers: [provideRouter(routes)],
    }).compileComponents();

    const shellStatus = TestBed.inject(ShellStatusService);
    shellStatus.apiHealth.set('offline');

    const fixture = TestBed.createComponent(LandingPageComponent);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('main#main-content')).not.toBeNull();
    expect(el.querySelector('[data-testid="landing-offline-badge"]')?.textContent).toContain(
      'O serviço está offline',
    );
    expect(el.querySelector('[data-testid="landing-video-thumbnail"]')).not.toBeNull();
    expect(fixture.componentInstance.referenceLandmarks().length).toBe(63);
    expect(el.querySelector('[data-testid="landing-hand-preview"]')?.textContent?.trim()).toBe(
      'OLÁ',
    );
    expect(el.querySelectorAll('.sb-hand-joint')).toHaveLength(21);

    (el.querySelector('[data-testid="landing-play-video-btn"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    const videoEl = el.querySelector('[data-testid="landing-demo-video"]') as HTMLVideoElement;
    expect(videoEl).not.toBeNull();
    expect(videoEl.getAttribute('src')).toContain('ola-onde-fica-o-banheiro.webm');
    expect(playSpy).toHaveBeenCalledTimes(1);
    expect(videoEl.querySelector('track')?.getAttribute('src')).toContain(
      'ola-onde-fica-o-banheiro.vtt',
    );
    fixture.componentInstance.toggleDemoSpeed();
    expect(videoEl.playbackRate).toBe(0.5);
    fixture.componentInstance.toggleDemoCaptions();
    expect(fixture.componentInstance.demoCaptions()).toBe(false);

    (el.querySelector('[data-testid="landing-phrase-1"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(fixture.componentInstance.selectedConceptId()).toBe('NOUN_WATER');
    const navigate = jest.spyOn(TestBed.inject(Router), 'navigate').mockResolvedValue(true);
    (el.querySelector('[data-testid="landing-cta-translator"]') as HTMLButtonElement).click();
    expect(navigate).toHaveBeenCalledWith(['/translator'], {
      queryParams: { mode: 'sign-to-text' },
    });
    (el.querySelector('[data-testid="landing-select-sign-btn"]') as HTMLButtonElement).click();
    expect(navigate).toHaveBeenCalledWith(['/training'], {
      queryParams: { tab: 'tutor', concept: 'NOUN_WATER' },
    });

    (el.querySelector('[data-testid="landing-show-correction-btn"]') as HTMLButtonElement).click();
    fixture.detectChanges();
    expect(el.querySelector('[data-testid="tutor-overall-band"]')?.textContent?.trim()).toBe('Red');
    expect(el.querySelector('[data-testid="tutor-primary-instruction"]')?.textContent).toContain(
      'Indicador',
    );
  });
});
