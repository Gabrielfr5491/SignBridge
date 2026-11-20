import { TestBed } from '@angular/core/testing';
import { AppComponent } from './app.component';

describe('AppComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AppComponent],
    }).compileComponents();
  });

  it('should render the walking skeleton shell with telemetry and accessible captions', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(fixture.componentInstance.title()).toBe('SignBridge 3D');
    expect(compiled.querySelector('h1')?.textContent).toContain('SignBridge 3D');
    expect(compiled.querySelector('main#main-content')).not.toBeNull();
    expect(compiled.querySelector('[role="status"][aria-live="polite"]')).not.toBeNull();
    expect(compiled.querySelector('[data-testid="connection-status"]')?.textContent).toContain(
      'Desconectado',
    );
    expect(compiled.querySelector('[data-testid="avatar-frames-count"]')?.textContent).toContain(
      '0',
    );
  });

  it('updates avatar frame counter when pulsing left hand manually', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();

    const button = fixture.nativeElement.querySelector(
      '[data-testid="pulse-btn"]',
    ) as HTMLButtonElement;
    button.click();
    fixture.detectChanges();

    const countText = fixture.nativeElement.querySelector(
      '[data-testid="avatar-frames-count"]',
    )?.textContent;
    expect(countText?.trim()).toBe('1');
  });
});
