import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { UserListItemDto } from '../../../api/schema';
import { StudentsComponent } from './students.component';
import { EMPTY_STUDENT_FILTERS, filterStudents, toStudentRowView } from './students-view';

function student(i: number, overrides: Partial<UserListItemDto> = {}): UserListItemDto {
  return {
    id: `s${i}`,
    enrollmentNumber: 100 + i,
    matricula: `ITS/V/${String(i).padStart(5, '0')}`,
    fullName: `Alumno ${String(i).padStart(2, '0')}`,
    email: `a${i}@example.test`,
    phone: null,
    role: 'Student',
    extraRoles: [],
    status: 'Active',
    regionName: 'Región Virtual',
    modality: 'Online',
    currentTerm: 1,
    plan: 'Quarterly',
    teachingRegionNames: [],
    ...overrides,
  };
}

describe('students-view (ADR-034)', () => {
  const list = [
    student(1),
    student(2, { modality: 'Onsite', regionName: 'Región Cuautla', plan: 'Semester', currentTerm: 3 }),
    student(3, { modality: 'Onsite', regionName: 'Región San Miguel' }),
    student(4, { status: 'Inactive' }),
    student(5, { currentTerm: 10 }),
  ];

  it('filters in cascade like Calificaciones', () => {
    const ids = (f: Partial<typeof EMPTY_STUDENT_FILTERS>) => filterStudents(list, { ...EMPTY_STUDENT_FILTERS, ...f }).map((s) => s.id);
    expect(ids({ modality: 'Onsite' })).toEqual(['s2', 's3']);
    expect(ids({ modality: 'Onsite', regionName: 'Región Cuautla' })).toEqual(['s2']);
    expect(ids({ modality: 'Online', regionName: 'Región Cuautla' })).toEqual(['s1', 's4', 's5']); // la región solo aplica a Presencial
    expect(ids({ plan: 'Semester', term: 3 })).toEqual(['s2']);
    expect(ids({ status: 'Active' })).toEqual(['s1', 's2', 's3']);
    expect(ids({ status: 'Inactive' })).toEqual(['s4']);
    expect(ids({ status: 'Graduated' })).toEqual(['s5']);
    expect(ids({ search: 'its/v/00003' })).toEqual(['s3']);
    expect(ids({ search: 'a2@example' })).toEqual(['s2']);
  });

  it('builds compact labels and status chips', () => {
    expect(toStudentRowView(list[1]!).planLabel).toBe('Semestral · 3º semestre');
    expect(toStudentRowView(list[0]!).statusLabel).toBe('Activo');
    expect(toStudentRowView(list[3]!)).toEqual(expect.objectContaining({ statusLabel: 'Baja', statusTone: 'is-muted', isInactive: true }));
    expect(toStudentRowView(list[4]!)).toEqual(expect.objectContaining({ statusLabel: 'Egresado', planLabel: 'Egresado' }));
  });
});

describe('StudentsComponent (ADR-034)', () => {
  beforeAll(() => {
    window.matchMedia ??= ((query: string) => ({ matches: false, media: query, addEventListener: () => {}, removeEventListener: () => {} }) as unknown as MediaQueryList);
  });

  function render(items: UserListItemDto[]) {
    TestBed.configureTestingModule({
      imports: [StudentsComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    const fixture = TestBed.createComponent(StudentsComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    // El drawer «Agregar alumno» también pide las regiones.
    const regionRequests = http.match((r) => r.url.endsWith('/catalog/regions'));
    regionRequests.forEach((req) => req.flush([
      { id: 'r1', code: 1, name: 'Región Cuautla', modalityScope: ['Onsite'] },
      { id: 'r2', code: 3, name: 'Región Virtual', modalityScope: ['Online'] },
    ]));
    http.expectOne((r) => r.url.endsWith('/users')).flush({ items, page: 1, pageSize: 500, totalItems: items.length, totalPages: 1 });
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const rows = () => el.querySelectorAll('tbody tr.shk-row');
    const range = () => el.querySelector('[data-testid="pager-range"]')?.textContent?.trim();
    const button = (text: string) => Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim() === text)!;
    return { fixture, el, rows, range, button, http };
  }

  it('shows 10 students per page and goes back to page 1 when a filter changes', async () => {
    const items = Array.from({ length: 24 }, (_, i) => student(i + 1, i < 4 ? { modality: 'Onsite', regionName: 'Región Cuautla' } : {}));
    const { fixture, rows, range, el, button } = render(items);

    expect(rows().length).toBe(10);
    expect(range()).toBe('1–10 de 24');

    el.querySelector<HTMLButtonElement>('button[aria-label="Página siguiente"]')!.click();
    fixture.detectChanges();
    expect(range()).toBe('11–20 de 24');

    button('Presencial').click();
    fixture.detectChanges();
    expect(range()).toBe('1–4 de 4');
    expect(el.querySelector('select[aria-label="Región"]')).not.toBeNull();

    button('Virtual').click();
    fixture.detectChanges();
    expect(el.querySelector('select[aria-label="Región"]')).toBeNull();
    expect(range()).toBe('1–10 de 20');
  });

  it('offers the row actions in a hover pill and deletes an inactive student directly', () => {
    const { fixture, el, http } = render([student(1, { status: 'Inactive' })]);
    const actions = Array.from(el.querySelectorAll('tbody tr.shk-row .shk-row-action')).map((a) => a.getAttribute('data-action'));
    expect(actions).toEqual(['kardex', 'documents', 'edit', 'status', 'delete']);
    expect(el.querySelector('[data-testid="status-chip"]')!.textContent!.trim()).toBe('Baja');

    el.querySelector<HTMLButtonElement>('[data-action="delete"]')!.click();
    fixture.detectChanges();
    expect(el.textContent).toContain('ya está dado de baja');

    const checkbox = el.querySelector<HTMLInputElement>('.dialog input[type="checkbox"]')!;
    checkbox.checked = true;
    checkbox.dispatchEvent(new Event('change'));
    fixture.detectChanges();
    Array.from(el.querySelectorAll<HTMLButtonElement>('.dialog button')).find((b) => b.textContent?.includes('Eliminar definitivamente'))!.click();

    http.expectNone((r) => r.url.endsWith('/students/s1/status'));
    http.expectOne((r) => r.method === 'DELETE' && r.url.endsWith('/students/s1'));
  });
});
