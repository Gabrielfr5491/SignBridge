import { TestBed } from '@angular/core/testing';
import { TutorHandOverlayComponent } from './tutor-hand-overlay.component';
import { buildSyntheticStudioFrames } from './training.contracts';

describe('TutorHandOverlayComponent', () => {
  let getContextSpy: jest.SpyInstance;

  beforeEach(() => {
    getContextSpy = jest
      .spyOn(HTMLCanvasElement.prototype, 'getContext')
      .mockImplementation(() => null);
  });

  afterEach(() => {
    getContextSpy.mockRestore();
  });

  it('renders band, hex color, and red joint hints accurately', async () => {
    await TestBed.configureTestingModule({
      imports: [TutorHandOverlayComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(TutorHandOverlayComponent);
    const frame = buildSyntheticStudioFrames(2)[0];

    fixture.componentRef.setInput('landmarks', frame.rightHandWorldLandmarks);
    fixture.componentRef.setInput('latencyMs', 12.4);
    fixture.componentRef.setInput('evaluation', {
      conceptId: 'VERB_HELP',
      mirrorTargetForLeftHanded: false,
      overallBand: 'Red',
      overallColorHex: '#EF4444',
      averageErrorDegrees: 19.5,
      maxErrorDegrees: 54.0,
      worstJointName: 'RightHandIndex1',
      serverEvaluationMs: 0.5,
      joints: [
        {
          jointName: 'RightHandIndex1',
          fingerName: 'Index',
          phalanxIndex: 1,
          angularErrorDegrees: 54.0,
          band: 'Red',
          colorHex: '#EF4444',
          hint: "Ajuste a articulação 'RightHandIndex1': desvio de 54.0° (acima de 25°).",
        },
      ],
      redHints: ["Ajuste a articulação 'RightHandIndex1': desvio de 54.0° (acima de 25°)."],
    });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="tutor-overall-band"]')?.textContent?.trim()).toBe('Red');
    expect(el.querySelector('[data-testid="tutor-overall-color"]')?.textContent?.trim()).toBe(
      '#EF4444',
    );
    expect(el.querySelector('[data-testid="tutor-max-error"]')?.textContent?.trim()).toBe('54.0°');
    expect(el.querySelector('[data-testid="tutor-red-hints"]')?.textContent).toContain(
      'RightHandIndex1',
    );
    expect(el.querySelector('[data-testid="tutor-primary-instruction"]')?.textContent).toContain(
      'Dedo Indicador',
    );
    expect(
      el.querySelector('[data-testid="tutor-primary-instruction"]')?.textContent,
    ).not.toContain('RightHandIndex1');
  });

  it('shows Ainda não avaliado before hand detection or evaluation', async () => {
    await TestBed.configureTestingModule({
      imports: [TutorHandOverlayComponent],
    }).compileComponents();

    const fixture = TestBed.createComponent(TutorHandOverlayComponent);
    fixture.componentRef.setInput('landmarks', []);
    fixture.componentRef.setInput('evaluation', null);
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelector('[data-testid="tutor-human-status"]')?.textContent?.trim()).toBe(
      'Ainda não avaliado',
    );
  });
});
