import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { GradeMatrixResponseDto } from '../../../api/schema';
import { StudentGradesDialogComponent } from './student-grades-dialog.component';

const MATRIX: GradeMatrixResponseDto = {
  periodId: 'p1',
  periodName: '2026-2',
  modality: 'Online',
  plan: 'Quarterly',
  regionId: null,
  regionName: 'Virtual',
  term: 1,
  termLabel: 'Primer cuatrimestre',
  subjects: [
    { id: 's1', code: 'BIB101', name: 'Introducción a la Biblia', displayOrder: 1 },
    { id: 's2', code: 'HOM101', name: 'Homilética I', displayOrder: 2 },
  ],
  rows: [
    {
      studentId: 'a1',
      enrollmentNumber: 1001,
      matricula: 'ITS-1001',
      fullName: 'Ana Pérez',
      regionName: 'Región Virtual',
      cells: [{ subjectId: 's1', grade: 8.5, capturedValue: 8.5, isAdjusted: false, notPresented: false }],
      average: 8.5,
      gradedCount: 1,
    },
  ],
  studentsInOtherPlan: 0,
};

describe('StudentGradesDialogComponent', () => {
  function render() {
    TestBed.configureTestingModule({
      imports: [StudentGradesDialogComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(StudentGradesDialogComponent);
    fixture.componentRef.setInput('matrix', MATRIX);
    fixture.componentRef.setInput('student', MATRIX.rows[0]);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement, http: TestBed.inject(HttpTestingController) };
  }

  function type(input: HTMLInputElement, value: string) {
    input.value = value;
    input.dispatchEvent(new Event('input'));
  }

  it('prefills saved grades, flags values under 7 and sends only the changed subjects (no region in Virtual)', () => {
    const { fixture, el, http } = render();
    const inputs = el.querySelectorAll<HTMLInputElement>('input[inputmode="decimal"]');
    expect(inputs[0]!.value).toBe('8.5');
    expect(inputs[1]!.value).toBe('');

    type(inputs[1]!, '6.4');
    fixture.detectChanges();
    expect(el.textContent).toContain('Se registrará como 7.0');

    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    const req = http.expectOne((r) => r.url.endsWith('/academic/grades/matrix'));
    expect(req.request.method).toBe('PUT');
    expect(req.request.body).toEqual({
      modality: 'Online',
      regionId: null,
      plan: 'Quarterly',
      term: 1,
      entries: [{ studentId: 'a1', subjectId: 's2', grade: 6.4 }],
    });
    req.flush({ saved: 1, adjusted: 1, unchanged: 0, errors: [] });
    http.verify();
  });

  it('does not save while a value is invalid', () => {
    const { fixture, el, http } = render();
    type(el.querySelectorAll<HTMLInputElement>('input[inputmode="decimal"]')[1]!, '8.75');
    fixture.detectChanges();
    expect(el.querySelector('.field.invalid')).not.toBeNull();
    (el.querySelector('form') as HTMLFormElement).dispatchEvent(new Event('submit'));
    http.expectNone((r) => r.url.endsWith('/academic/grades/matrix'));
  });
});
