import { provideZonelessChangeDetection } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { GradeMatrixResponseDto, GradeMatrixRowDto } from '../../../api/schema';
import { GradeMatrixComponent } from './grade-matrix.component';
import { canLoadGroup, skippedMessage } from './grades.component';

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
      cells: [
        { subjectId: 's1', grade: 7, capturedValue: 5.5, isAdjusted: true, notPresented: false },
        { subjectId: 's2', grade: 9.6, capturedValue: 9.6, isAdjusted: false, notPresented: false },
      ],
      average: 8.3,
      gradedCount: 2,
      reportCardId: 'card-1',
    },
    {
      studentId: 'a2',
      enrollmentNumber: 1002,
      matricula: null,
      fullName: 'Benito Ruiz',
      regionName: 'Región Virtual',
      cells: [],
      average: null,
      gradedCount: 0,
    },
  ],
  studentsInOtherPlan: 0,
};

describe('GradeMatrixComponent', () => {
  function render(search = '') {
    TestBed.configureTestingModule({ imports: [GradeMatrixComponent], providers: [provideZonelessChangeDetection()] });
    const fixture = TestBed.createComponent(GradeMatrixComponent);
    fixture.componentRef.setInput('matrix', MATRIX);
    fixture.componentRef.setInput('search', search);
    fixture.detectChanges();
    return { fixture, el: fixture.nativeElement as HTMLElement };
  }

  it('is read-only: shows grades as labels, marks adjusted ones and the server average (RN-25, RN-28)', () => {
    const { el } = render();
    expect(el.querySelector('tbody input')).toBeNull();
    const firstRow = el.querySelectorAll('tbody tr')[0]!;
    expect(firstRow.querySelectorAll('.grade')[1]!.textContent).toContain('9.6');
    expect(firstRow.querySelector('.marker.adj')).not.toBeNull();
    expect(firstRow.querySelector('.avg')!.textContent).toContain('8.3');
  });

  afterEach(() => document.querySelectorAll('.shk-tooltip').forEach((t) => t.remove()));

  it('shows «Pend.» with a custom tooltip (no native title) when a subject has no grade yet', async () => {
    const { el } = render();
    const pending = el.querySelectorAll<HTMLElement>('tbody tr')[1]!.querySelectorAll<HTMLElement>('td.cell.pending');
    expect(pending.length).toBe(2);
    expect(pending[0]!.textContent).toContain('Pend.');
    expect(pending[0]!.hasAttribute('title')).toBe(false);

    pending[0]!.dispatchEvent(new FocusEvent('focusin'));
    await new Promise((resolve) => setTimeout(resolve, 5));
    expect(document.querySelector('.shk-tooltip')!.textContent).toBe('Introducción a la Biblia: calificación pendiente');
  });

  it('emits the row for each available hover action (report card only when it can be issued, ADR-029)', () => {
    const { fixture, el } = render();
    const emitted: Record<string, GradeMatrixRowDto | undefined> = {};
    fixture.componentInstance.captureGrades.subscribe((row) => (emitted['capture'] = row));
    fixture.componentInstance.editStudent.subscribe((row) => (emitted['edit'] = row));
    fixture.componentInstance.downloadReportCard.subscribe((row) => (emitted['reportCard'] = row));
    fixture.componentInstance.deleteStudent.subscribe((row) => (emitted['delete'] = row));

    const buttons = el.querySelectorAll('tbody tr')[1]!.querySelectorAll<HTMLButtonElement>('.row-actions button');
    expect(buttons.length).toBe(4);
    expect(buttons[0]!.getAttribute('aria-label')).toBe('Capturar calificaciones de Benito Ruiz');
    buttons.forEach((b) => b.click());

    expect(emitted['capture']?.studentId).toBe('a2');
    expect(emitted['reportCard']).toBeUndefined(); // Benito no tiene calificaciones: boleta no disponible
    expect(emitted['edit']?.studentId).toBe('a2');
    expect(emitted['delete']?.studentId).toBe('a2');
  });

  it('filters students by the search text', () => {
    const { el } = render('benito');
    const rows = el.querySelectorAll('tbody tr');
    expect(rows.length).toBe(1);
    expect(rows[0]!.textContent).toContain('Benito Ruiz');
  });
});

describe('GradeMatrixComponent «Descargar boleta» (ADR-029)', () => {
  const complete: GradeMatrixRowDto = {
    studentId: 'a3',
    enrollmentNumber: 1003,
    matricula: 'ITS-1003',
    fullName: 'Carla Peña',
    regionName: 'Región Virtual',
    cells: [
      { subjectId: 's1', grade: 9, capturedValue: 9, isAdjusted: false, notPresented: false },
      { subjectId: 's2', grade: 8, capturedValue: 8, isAdjusted: false, notPresented: false },
    ],
    average: 8.5,
    gradedCount: 2,
  };

  function render(downloading: string | null = null) {
    TestBed.configureTestingModule({ imports: [GradeMatrixComponent], providers: [provideZonelessChangeDetection()] });
    const fixture = TestBed.createComponent(GradeMatrixComponent);
    fixture.componentRef.setInput('matrix', { ...MATRIX, rows: [...MATRIX.rows, complete] });
    fixture.componentRef.setInput('downloadingStudentId', downloading);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const [frozen, incomplete, ready] = Array.from(el.querySelectorAll<HTMLButtonElement>('[data-action="report-card"]'));
    return { fixture, frozen: frozen!, incomplete: incomplete!, ready: ready! };
  }

  it('is available when the term is frozen or every subject has a grade, and says what is missing otherwise', () => {
    const { fixture, frozen, incomplete, ready } = render();
    const emitted: string[] = [];
    fixture.componentInstance.downloadReportCard.subscribe((row) => emitted.push(row.studentId));

    expect(frozen.getAttribute('aria-disabled')).toBe('false');
    expect(ready.getAttribute('aria-disabled')).toBe('false');
    expect(ready.getAttribute('aria-label')).toBe('Descargar boleta de Carla Peña');
    expect(incomplete.getAttribute('aria-disabled')).toBe('true');
    expect(incomplete.classList).toContain('unavailable');
    expect(incomplete.getAttribute('aria-label')).toContain('Faltan 2 calificaciones: Introducción a la Biblia, Homilética I');
    expect(fixture.nativeElement.querySelector('.provisional-dot')).toBeNull();

    incomplete.click();
    ready.click();
    frozen.click();
    expect(emitted).toEqual(['a3', 'a1']);
  });

  it('shows a spinner while downloading and ignores further clicks', () => {
    const { fixture, ready } = render('a3');
    const emitted: string[] = [];
    fixture.componentInstance.downloadReportCard.subscribe((row) => emitted.push(row.studentId));
    expect(ready.querySelector('.spinner')).not.toBeNull();
    expect(ready.getAttribute('aria-disabled')).toBe('true');
    ready.click();
    expect(emitted).toEqual([]);
  });
});

describe('skippedMessage (ADR-029)', () => {
  it('names who was left out of the bulk report cards', () => {
    expect(skippedMessage(['Ana'])).toBe('Se omitió 1 alumno con calificaciones pendientes: Ana.');
    expect(skippedMessage(['A', 'B', 'C', 'D', 'E', 'F'])).toBe('Se omitieron 6 alumnos con calificaciones pendientes: A, B, C, D y 2 más.');
  });
});

describe('canLoadGroup (ADR-027)', () => {
  it('loads Virtual without a region but requires one for Presencial', () => {
    expect(canLoadGroup({ modality: 'Online', regionId: null })).toBe(true);
    expect(canLoadGroup({ modality: 'Onsite', regionId: null })).toBe(false);
    expect(canLoadGroup({ modality: 'Onsite', regionId: 'r1' })).toBe(true);
  });
});

describe('GradeMatrixComponent pagination (ADR-031)', () => {
  const many: GradeMatrixRowDto[] = Array.from({ length: 24 }, (_, i) => ({
    studentId: `p${i + 1}`,
    enrollmentNumber: 2000 + i,
    matricula: null,
    fullName: `Alumno ${String(i + 1).padStart(2, '0')}`,
    regionName: 'Región Virtual',
    cells: [],
    average: null,
    gradedCount: 0,
  }));

  function render(search = '') {
    TestBed.configureTestingModule({ imports: [GradeMatrixComponent], providers: [provideZonelessChangeDetection()] });
    const fixture = TestBed.createComponent(GradeMatrixComponent);
    fixture.componentRef.setInput('matrix', { ...MATRIX, rows: many });
    fixture.componentRef.setInput('search', search);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const names = () => Array.from(el.querySelectorAll('tbody tr')).map((tr) => tr.querySelector('.student-name, td')?.textContent ?? '');
    const range = () => el.querySelector('[data-testid="pager-range"]')?.textContent?.trim();
    const button = (label: string) => el.querySelector<HTMLButtonElement>(`button[aria-label="${label}"]`)!;
    return { fixture, el, names, range, button };
  }

  it('shows 10 students per page with "1–10 de 24" and moves between pages', () => {
    const { fixture, el, range, button } = render();
    expect(el.querySelectorAll('tbody tr').length).toBe(10);
    expect(range()).toBe('1–10 de 24');
    expect(button('Página anterior').disabled).toBe(true);

    button('Página siguiente').click();
    fixture.detectChanges();
    expect(range()).toBe('11–20 de 24');
    expect(el.querySelector('tbody tr')!.textContent).toContain('Alumno 11');

    button('Página siguiente').click();
    fixture.detectChanges();
    expect(range()).toBe('21–24 de 24');
    expect(el.querySelectorAll('tbody tr').length).toBe(4);
    expect(button('Página siguiente').disabled).toBe(true);
  });

  it('goes back to page 1 when the search changes', () => {
    const { fixture, range, button } = render();
    button('Página siguiente').click();
    fixture.detectChanges();
    expect(range()).toBe('11–20 de 24');

    fixture.componentRef.setInput('search', 'alumno 2');
    fixture.detectChanges();
    expect(range()).toBe('1–5 de 5'); // Alumno 20–24
  });

  it('hides the page buttons when everything fits in one page', () => {
    const { fixture, el, range } = render('alumno 0');
    fixture.detectChanges();
    expect(range()).toBe('1–9 de 9');
    expect(el.querySelector('.pager-buttons')).toBeNull();
  });
});
