import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { FormsModule } from '@angular/forms';
import { of } from 'rxjs';
import { catchError, map, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { KardexResponseDto, PagedResultDto, RegionListItemDto, UserListItemDto } from '../../../api/schema';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { TooltipDirective } from '../../../shared/ui/tooltip/tooltip.directive';
import { FilterToggleComponent } from '../../../shared/ui/filter-toggle/filter-toggle.component';
import { PaginatorComponent } from '../../../shared/ui/paginator/paginator.component';
import { createPager } from '../../../shared/ui/paginator/pager';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { AddStudentDrawerComponent } from './add-student-drawer.component';
import { AcademicDocumentsComponent } from '../kardex/academic-documents.component';
import { EditUserDrawerComponent } from '../users/edit-user-drawer.component';
import { DeletableStudent, DeleteStudentDialogComponent, DeleteStudentOutcome } from '../grades/delete-student-dialog.component';
import {
  EMPTY_STUDENT_FILTERS,
  StudentFilters,
  StudentRowView,
  filterStudents,
  toStudentRowView,
} from './students-view';

interface StudentsLoad {
  readonly status: 'loading' | 'ready' | 'error';
  readonly page: PagedResultDto<UserListItemDto> | null;
}

/**
 * Alumnos (ADR-034): mismo lenguaje visual y de uso que Calificaciones — barra de filtros
 * (Modalidad → Región solo en Presencial → Plan → Cuatrimestre/Semestre → Estatus + búsqueda), tabla
 * limpia de 4 columnas con chips, 10 por página y las acciones en una píldora flotante al pasar el
 * mouse (Ver Kardex, Documentos, Editar, Dar de baja/Reactivar, Eliminar).
 *
 * Datos: GetUsersQuery con Role=Student (el backend ya acota por región a coordinadores y
 * secretarios, RN-09). El endpoint pagina en el servidor pero no filtra por modalidad/plan/término,
 * así que se piden hasta 500 y se filtra y pagina en el cliente; si algún día hay más de 500 alumnos
 * habrá que mover estos filtros al servidor (anotado en ADR-034).
 */
@Component({
  selector: 'shk-students',
  imports: [
    ButtonComponent,
    FormsModule,
    RouterLink,
    TooltipDirective,
    PaginatorComponent,
    FilterToggleComponent,
    AddStudentDrawerComponent,
    AcademicDocumentsComponent,
    EditUserDrawerComponent,
    DeleteStudentDialogComponent,
  ],
  templateUrl: './students.component.html',
  styleUrl: './students.component.css',
})
export class StudentsComponent extends SubscriberComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);

  static readonly FETCH_LIMIT = 500;

  protected readonly refreshTick = signal(0);
  protected readonly drawerOpen = signal(false);
  protected readonly filters = signal<StudentFilters>(EMPTY_STUDENT_FILTERS);
  protected readonly editingUser = signal<UserListItemDto | null>(null);
  protected readonly deletingStudent = signal<DeletableStudent | null>(null);
  protected readonly statusUpdatingId = signal<string | null>(null);

  protected readonly regions = toSignal(
    this.api.get<RegionListItemDto[]>('/catalog/regions').pipe(catchError(() => of<RegionListItemDto[]>([]))),
    { initialValue: [] as RegionListItemDto[] },
  );
  protected readonly onsiteRegions = computed(() => this.regions().filter((r) => r.modalityScope.includes('Onsite')));

  private readonly response = toSignal<StudentsLoad, StudentsLoad>(
    toObservable(this.refreshTick).pipe(
      switchMap(() =>
        this.api.get<PagedResultDto<UserListItemDto>>('/users', { role: 'Student', pageSize: StudentsComponent.FETCH_LIMIT }).pipe(
          map((page): StudentsLoad => ({ status: 'ready', page })),
          catchError(() => of<StudentsLoad>({ status: 'error', page: null })),
        ),
      ),
    ),
    { initialValue: { status: 'loading', page: null } },
  );

  protected readonly loadState = computed(() => this.response().status);
  private readonly allStudents = computed(() => this.response().page?.items ?? []);
  protected readonly hasDiploma = computed(() => this.allStudents().some((s) => s.modality === 'Diploma'));
  protected readonly truncated = computed(() => (this.response().page?.totalItems ?? 0) > StudentsComponent.FETCH_LIMIT);

  protected readonly filtered = computed<StudentRowView[]>(() =>
    filterStudents(this.allStudents(), this.filters()).map(toStudentRowView),
  );
  protected readonly pager = createPager(() => this.filtered(), () => this.filters());

  /** Renglón con el panel «Documentos» abierto (ADR-021): boletas congeladas, Kardex oficial o constancia. */
  protected readonly documentsStudentId = signal<string | null>(null);
  protected readonly documentsKardex = toSignal(
    toObservable(this.documentsStudentId).pipe(
      switchMap((id) => (id ? this.api.get<KardexResponseDto>(`/kardex/${id}`).pipe(catchError(() => of(null))) : of(null))),
    ),
    { initialValue: null as KardexResponseDto | null },
  );

  protected readonly termOptions = [1, 2, 3, 4, 5, 6];
  protected readonly termUnit = computed(() => (this.filters().plan === 'Semester' ? 'Semestre' : this.filters().plan === 'Quarterly' ? 'Cuatrimestre' : 'Término'));

  protected setFilter<K extends keyof StudentFilters>(key: K, value: StudentFilters[K]): void {
    this.filters.update((current) => {
      const next = { ...current, [key]: value };
      // Región solo aplica a Presencial (misma regla que Calificaciones).
      if (key === 'modality' && value !== 'Onsite') next.regionName = null;
      return next;
    });
  }

  protected clearFilters(): void {
    this.filters.set(EMPTY_STUDENT_FILTERS);
  }

  /** ADR-035: en celular los filtros (salvo la búsqueda) se pliegan detrás de un botón. */
  protected readonly filtersOpen = signal(false);
  protected readonly activeFilterCount = computed(() => {
    const f = this.filters();
    return [f.modality, f.regionName, f.plan, f.term, f.status].filter((v) => v !== null).length;
  });

  protected readonly hasActiveFilters = computed(() => JSON.stringify(this.filters()) !== JSON.stringify(EMPTY_STUDENT_FILTERS));

  protected toggleDocuments(studentId: string): void {
    this.documentsStudentId.update((current) => (current === studentId ? null : studentId));
  }

  protected askDelete(view: StudentRowView): void {
    const s = view.student;
    this.deletingStudent.set({
      studentId: s.id,
      fullName: s.fullName,
      matricula: s.matricula,
      enrollmentNumber: s.enrollmentNumber,
      alreadyInactive: s.status === 'Inactive',
    });
  }

  protected onDeleted(outcome: DeleteStudentOutcome): void {
    const name = this.deletingStudent()?.fullName ?? 'El alumno';
    this.deletingStudent.set(null);
    this.toast.success(outcome === 'deleted' ? `${name} fue eliminado.` : `${name} fue dado de baja.`);
    this.reload();
  }

  protected reload(): void {
    this.refreshTick.update((n) => n + 1);
  }

  protected toggleStatus(view: StudentRowView): void {
    const student = view.student;
    if (this.statusUpdatingId() !== null) return;
    const activating = student.status === 'Inactive';
    if (!activating) {
      // Dar de baja usa el mismo diálogo que Calificaciones (sin marcar «eliminar»).
      this.askDelete(view);
      return;
    }

    this.statusUpdatingId.set(student.id);
    this.subs.sink = this.api
      .post<void>(`/students/${student.id}/status`, { active: true })
      .pipe(
        map(() => ({ ok: true as const })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.statusUpdatingId.set(null);
        if (!result.ok) {
          this.toast.error(result.error?.error?.detail ?? 'No se pudo reactivar al alumno.');
          return;
        }
        this.toast.success(`${student.fullName} fue reactivado.`);
        this.reload();
      });
  }
}
