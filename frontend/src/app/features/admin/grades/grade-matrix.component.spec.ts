import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { GradeMatrixResponseDto } from '../../../api/schema';
import { GradeMatrixComponent, cellKey } from './grade-matrix.component';

const MATRIX: GradeMatrixResponseDto = {
  periodId: 'p1',
  periodName: '2026-2',
  modality: 'Online',
  plan: 'Quarterly',
  regionId: 'r1',
  regionName: 'Cuautla Online',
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
      regionName: 'Cuautla Online',
      cells: [
        { subjectId: 's1', grade: 7, capturedValue: 5.5, isAdjusted: true, notPresented: false },
        { subjectId: 's2', grade: 9.6, capturedValue: 9.6, isAdjusted: false, notPresented: false },
      ],
      average: 8.3,
      gradedCount: 2,
    },
    {
      studentId: 'a2',
      enrollmentNumber: 1002,
      matricula: null,
      fullName: 'Benito Ruiz',
      regionName: 'Cuautla Online',
      cells: [],
      average: null,
      gradedCount: 0,
    },
  ],
  excludedStudentsWithOtherPlan: 0,
};

describe('GradeMatrixComponent', () => {
  function render(drafts: Record<string, string> = {}, search = '') {
    TestBed.configureTestingModule({ imports: [GradeMatrixComponent], providers: [provideZonelessChangeDetection()] });
    const fixture = TestBed.createComponent(GradeMatrixComponent);
    fixture.componentRef.setInput('matrix', MATRIX);
    fixture.componentRef.setInput('drafts', drafts);
    fixture.componentRef.setInput('search', search);
    fixture.detectChanges();
    return fixture.nativeElement as HTMLElement;
  }

  it('marks adjusted grades and shows the truncated average (RN-25, RN-28)', () => {
    const el = render();
    const firstRow = el.querySelectorAll('tbody tr')[0]!;
    expect(firstRow.querySelector('.marker.adj')).not.toBeNull();
    // (7.0 + 9.6) / 2 = 8.3
    expect(firstRow.querySelector('.avg')!.textContent).toContain('8.3');
  });

  it('flags drafts as dirty and invalid values as errors', () => {
    const el = render({ [cellKey('a2', 's1')]: '8.75', [cellKey('a2', 's2')]: '9' });
    const secondRow = el.querySelectorAll('tbody tr')[1]!;
    const cells = secondRow.querySelectorAll('td.cell');
    expect(cells[0]!.classList.contains('invalid')).toBe(true);
    expect(cells[1]!.classList.contains('dirty')).toBe(true);
  });

  it('filters students by the search text', () => {
    const el = render({}, 'benito');
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(1);
    expect(rows[0]!.textContent).toContain('Benito Ruiz');
  });
});
