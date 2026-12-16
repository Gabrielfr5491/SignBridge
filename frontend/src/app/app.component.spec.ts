import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AppComponent } from './app.component';
import { routes } from './app.routes';
import { ShellStatusService } from './config/shell-status.service';

describe('AppComponent', () => {
  it('renders shell header, navigation links, status badges, and router outlet', async () => {
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [provideRouter(routes)],
    }).compileComponents();

    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();
    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('.sb-header .brand')?.textContent).toContain('SignBridge');
    expect(
      compiled.querySelector('[data-testid="landing-cta-translator"]')?.getAttribute('href'),
    ).toContain('/translator?mode=sign-to-text');
    fixture.componentInstance.activeRoute.set('translator');
    fixture.detectChanges();
    expect(compiled.querySelector('.sb-title')?.textContent?.trim()).toBe('SignBridge');
    expect(compiled.querySelector('.sb-nav a[href="/demonstracao"]')?.textContent?.trim()).toBe(
      'Atendimento',
    );
    expect(compiled.querySelector('a.skip-link[href="#main-content"]')).not.toBeNull();
    expect(compiled.querySelector('img.sb-brand-svg[src="favicon.svg"][alt=""]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="nav-landing-link"]')?.textContent).toContain(
      'Início',
    );
    expect(compiled.querySelector('[data-testid="nav-translator-link"]')?.textContent).toContain(
      'Tradutor',
    );
    expect(compiled.querySelector('[data-testid="nav-training-link"]')?.textContent).toContain(
      'Tutor',
    );
    expect(compiled.querySelector('[data-testid="nav-room-link"]')?.textContent).toContain('Sala');
    expect(compiled.querySelector('[data-testid="nav-room-link"] .sb-beta-tag')?.textContent).toBe(
      'Beta',
    );
    expect(compiled.querySelector('[data-testid="api-health-pill"]')).not.toBeNull();
    expect(compiled.querySelector('router-outlet')).not.toBeNull();
  });

  it('tracks active route and reflects shared ShellStatusService state', async () => {
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [provideRouter(routes)],
    }).compileComponents();

    const shellStatus = TestBed.inject(ShellStatusService);
    const fixture = TestBed.createComponent(AppComponent);
    fixture.componentInstance.activeRoute.set('translator');
    fixture.detectChanges();

    shellStatus.avatarStageState.set('playing');
    shellStatus.apiHealth.set('ready');
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('[data-testid="api-health-pill"]')?.textContent).toContain(
      'Serviço: Online',
    );

    fixture.componentInstance.navigateTo('/translator');
    fixture.detectChanges();
    expect(fixture.componentInstance.activeRoute()).toBe('translator');

    fixture.componentInstance.navigateTo('/training', 'tutor');
    fixture.detectChanges();
    expect(fixture.componentInstance.activeRoute()).toBe('training');

    fixture.componentInstance.navigateTo('/room');
    fixture.detectChanges();
    expect(fixture.componentInstance.activeRoute()).toBe('room');

    fixture.componentInstance.navigateTo('/');
    fixture.detectChanges();
    expect(fixture.componentInstance.activeRoute()).toBe('landing');
  });
});
