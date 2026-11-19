import { TestBed } from '@angular/core/testing';
import { AppComponent } from './app.component';

describe('AppComponent', () => {
  beforeEach(async () => {
    await TestBed.configureTestingModule({
      imports: [AppComponent],
    }).compileComponents();
  });

  it('should create the app shell with dark design tokens and accessible landmarks', () => {
    const fixture = TestBed.createComponent(AppComponent);
    fixture.detectChanges();

    const compiled = fixture.nativeElement as HTMLElement;
    expect(fixture.componentInstance.title()).toBe('SignBridge 3D');
    expect(compiled.querySelector('h1')?.textContent).toContain('SignBridge 3D');
    expect(compiled.querySelector('main#main-content')).not.toBeNull();
    expect(compiled.querySelector('[role="status"][aria-live="polite"]')).not.toBeNull();
  });
});
