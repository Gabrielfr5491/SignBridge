import { TestBed } from '@angular/core/testing';
import { getLocalReferenceHandMediaPipe } from './tutor-local-evaluator';
import {
  projectReference,
  TutorReferenceDiagramComponent,
} from './tutor-reference-diagram.component';

describe('Tutor reference diagram', () => {
  it('projects existing landmarks into a bounded diagram without inventing missing hands', () => {
    const landmarks = getLocalReferenceHandMediaPipe('NOUN_WATER', false, 'LIBRAS-BR');
    const points = projectReference(landmarks);
    expect(points).toHaveLength(21);
    expect(points.every((p) => p.x >= 0 && p.x <= 180 && p.y >= 0 && p.y <= 140)).toBe(true);
    expect(projectReference([])).toEqual([]);
    expect(projectReference(Array(63).fill(NaN))).toEqual([]);
  });
  it('renders labeled vector geometry with no video source', async () => {
    await TestBed.configureTestingModule({
      imports: [TutorReferenceDiagramComponent],
    }).compileComponents();
    const fixture = TestBed.createComponent(TutorReferenceDiagramComponent);
    fixture.componentRef.setInput(
      'landmarks',
      getLocalReferenceHandMediaPipe('VERB_HELP', false, 'LIBRAS-BR'),
    );
    fixture.componentRef.setInput('label', 'Postura de referência');
    fixture.detectChanges();
    expect(fixture.nativeElement.querySelectorAll('circle')).toHaveLength(21);
    expect(fixture.nativeElement.querySelector('svg').getAttribute('aria-label')).toBe(
      'Postura de referência',
    );
    expect(fixture.nativeElement.querySelector('video')).toBeNull();
  });
});
