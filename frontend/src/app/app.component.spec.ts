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
    expect(fixture.componentInstance.title()).toBe('SignBridge 3D');
    expect(compiled.querySelector('h1')?.textContent).toContain('SignBridge 3D');
    expect(compiled.querySelector('.sb-subtitle')?.textContent?.trim()).toBe(
      'Tradução entre texto, voz e línguas de sinais',
    );
    expect(compiled.querySelector('a.skip-link[href="#main-content"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="connection-status"]')?.textContent).toContain(
      'Câmera: Desconectado',
    );
    expect(compiled.querySelector('[data-testid="avatar-status-pill"]')?.textContent).toContain(
      'Avatar:',
    );
    expect(compiled.querySelector('[data-testid="nav-translator-link"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="nav-training-link"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="nav-room-link"]')).not.toBeNull();
    expect(compiled.querySelector('router-outlet')).not.toBeNull();
  });

  it('tracks active route and reflects shared ShellStatusService state', async () => {
    await TestBed.configureTestingModule({
      imports: [AppComponent],
      providers: [provideRouter(routes)],
    }).compileComponents();

    const shellStatus = TestBed.inject(ShellStatusService);
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();

    shellStatus.avatarStageState.set('playing');
    shellStatus.apiHealth.set('ready');
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(compiled.querySelector('[data-testid="avatar-status-pill"]')?.textContent).toContain(
      'Avatar: Reproduzindo',
    );
    expect(compiled.querySelector('[data-testid="api-health-pill"]')?.textContent).toContain(
      'Serviço: Online',
    );

    fixture.componentInstance.navigateTo('/room');
    fixture.detectChanges();
    expect(fixture.componentInstance.activeRoute()).toBe('room');
    expect(compiled.querySelector('[data-testid="avatar-status-pill"]')).toBeNull();
  });
});
