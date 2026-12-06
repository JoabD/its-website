import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { RouterLink } from '@angular/router';
import { combineLatest, of } from 'rxjs';
import { catchError, map, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import {
  CreateOfferingRequestDto,
  CurrentPeriodResponseDto,
  CurriculumSubjectDto,
  OfferingListItemDto,
  PagedResultDto,
  PromoteStudentsRequestDto,
  PromoteStudentsResponseDto,
  RegionListItemDto,
  StudyPlanDto,
  UserListItemDto,
} from '../../../api/schema';
import { AuthStore } from '../../../core/auth/auth.store';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { BadgeComponent } from '../../../shared/ui/badge/badge.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';

/**
 * Segundo rediseño de esta pantalla (2026-10: "esto es demasiado confuso para un usuario").
 *
 * El primer rediseño agregó la posibilidad de crear una materia+grupo, pero seguía exigiendo que
 * el usuario entendiera y escogiera "Plan" (Cuatrimestral/Semestral) Y "Cuatrimestre/semestre" por
 * separado, antes de poder siquiera elegir la materia — dos decisiones de más, con vocabulario
 * técnico, para algo que la materia ya sabe de sí misma. Simplificación real, no solo cosmética:
 *
 * - Agregar una materia ahora es UN formulario de 3 campos: Materia, Región, Profesor. El plan y el
 *   cuatrimestre/semestre salen solos de la materia elegida (ya vienen en CurriculumSubjectDto) —
 *   el usuario nunca tiene que saber qué es un "plan de estudios" para usar esta pantalla.
 * - Ya no hay que elegir primero "Cuatrimestral" o "Semestral" para poder ver o agregar algo: la
 *   lista de abajo muestra TODAS las materias asignadas juntas, cada una con su cuatrimestre o
 *   semestre como una etiqueta, y se puede filtrar escribiendo el nombre de la materia si la lista
 *   crece mucho.
 * - El texto ya no explica "pasos" ni usa palabras como "oferta" — dice lo que hace cada botón.
 *
 * Quien da la materia (el profesor) se asigna aquí mismo, al momento de agregarla — por eso esta
 * pantalla sirve tanto para "asignar materias a cuatrimestre/semestre" como para "asignar materias
 * a los profesores": son la misma acción. Reutiliza AssignTeacherCommand / RemoveOfferingCommand
 * (backend, ya existían) — el plan/término se derivan de subject.Plan / subject.TermNumber, el
 * backend no cambió.
 */
@Component({
  selector: 'shk-academic',
  imports: [CardComponent, BadgeComponent, ButtonComponent, RouterLink, FormsModule],
  templateUrl: './academic.component.html',
  styleUrl: './academic.component.css',
})
export class AcademicComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly auth = inject(AuthStore);

  protected readonly isAdmin = computed(() => this.auth.role() === 'Administrator');

  protected readonly searchText = signal('');
  protected readonly autoEnrolling = signal(false);
  private readonly refreshTick = signal(0);

  protected readonly createOpen = signal(false);
  protected readonly createSubjectId = signal('');
  protected readonly createRegionId = signal('');
  protected readonly createTeacherId = signal('');
  protected readonly creatingOffering = signal(false);
  protected readonly removingId = signal<string | null>(null);

  // --- "Promover alumnos" (2026-10, pedido explícito del cliente) ---
  protected readonly promotePlan = signal<StudyPlanDto>('Quarterly');
  protected readonly promoteFromTerm = signal(1);
  protected readonly promoting = signal(false);
  protected readonly promoteResult = signal<PromoteStudentsResponseDto | null>(null);

  protected readonly currentPeriod = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() =>
        this.api.get<CurrentPeriodResponseDto>('/academic/periods/current').pipe(catchError(() => of<CurrentPeriodResponseDto | null>(null))),
      ),
    ),
    { initialValue: null as CurrentPeriodResponseDto | null },
  );

  protected readonly offerings = toSignal(
    combineLatest([toObservable(this.currentPeriod), toObservable(this.refreshTick)]).pipe(
      switchMap(([period]) => {
        if (!period) return of<OfferingListItemDto[]>([]);
        return this.api.get<OfferingListItemDto[]>('/academic/offerings', { periodId: period.id }).pipe(
          catchError(() => of<OfferingListItemDto[]>([])),
        );
      }),
    ),
    { initialValue: [] as OfferingListItemDto[] },
  );

  protected readonly curriculum = toSignal(
    this.api.get<CurriculumSubjectDto[]>('/catalog/curriculum').pipe(catchError(() => of<CurriculumSubjectDto[]>([]))),
    { initialValue: [] as CurriculumSubjectDto[] },
  );

  protected readonly regions = toSignal(
    this.api.get<RegionListItemDto[]>('/catalog/regions').pipe(catchError(() => of<RegionListItemDto[]>([]))),
    { initialValue: [] as RegionListItemDto[] },
  );

  protected readonly teachers = toSignal(
    this.api.get<PagedResultDto<UserListItemDto>>('/users', { role: 'Teacher', pageSize: 500 }).pipe(
      map((result) => result.items),
      catchError(() => of<UserListItemDto[]>([])),
    ),
    { initialValue: [] as UserListItemDto[] },
  );

  /** Solo materias con cuatrimestre/semestre definido — las de diplomado (TermNumber null) se
   * matriculan por región, no por término (ver AutoEnrollmentPolicy.IsEligible en el backend), y
   * este formulario simplificado no las cubre todavía. */
  protected readonly quarterlySubjects = computed(() =>
    this.curriculum()
      .filter((s) => s.plan === 'Quarterly' && s.termNumber !== null)
      .sort((a, b) => (a.termNumber ?? 0) - (b.termNumber ?? 0) || a.name.localeCompare(b.name)),
  );

  protected readonly semesterSubjects = computed(() =>
    this.curriculum()
      .filter((s) => s.plan === 'Semester' && s.termNumber !== null)
      .sort((a, b) => (a.termNumber ?? 0) - (b.termNumber ?? 0) || a.name.localeCompare(b.name)),
  );

  protected readonly filteredOfferings = computed(() => {
    const search = this.searchText().trim().toLowerCase();
    const all = [...this.offerings()].sort(
      (a, b) => (a.termNumber ?? 0) - (b.termNumber ?? 0) || a.subjectName.localeCompare(b.subjectName),
    );
    return search ? all.filter((o) => o.subjectName.toLowerCase().includes(search)) : all;
  });

  protected readonly emptyMessage = computed(() => {
    if (this.searchText().trim()) return 'Ninguna materia coincide con tu búsqueda.';
    return this.isAdmin() ? 'Todavía no has agregado ninguna materia. Usa "+ Agregar materia" para empezar.' : 'Todavía no tienes materias asignadas.';
  });

  protected termLabel(offering: OfferingListItemDto): string {
    if (offering.termNumber === null) return 'Diplomado';
    return offering.plan === 'Semester' ? `Semestre ${offering.termNumber}` : `Cuatrimestre ${offering.termNumber}`;
  }

  protected openCreate(): void {
    this.createSubjectId.set('');
    this.createRegionId.set('');
    this.createTeacherId.set('');
    this.createOpen.set(true);
  }

  protected submitCreate(): void {
    const period = this.currentPeriod();
    const subjectId = this.createSubjectId();
    const regionId = this.createRegionId();
    const teacherId = this.createTeacherId();
    if (!period || !subjectId || !regionId || !teacherId) return;

    const body: CreateOfferingRequestDto = { periodId: period.id, subjectId, regionId, teacherId };

    this.creatingOffering.set(true);
    this.api.post<string>('/academic/offerings', body).pipe(
      tap({
        next: () => {
          this.toast.success('Materia agregada. Ya aparece en la lista de abajo.');
          this.createOpen.set(false);
          this.refreshTick.update((n) => n + 1);
        },
        error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo agregar la materia.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.creatingOffering.set(false));
  }

  protected removeOffering(offering: OfferingListItemDto): void {
    if (this.removingId() !== null) return;
    if (!confirm(`¿Quitar "${offering.subjectName}" (${offering.regionName}, ${offering.teacherName})? Esto no se puede deshacer y se perderían las calificaciones ya capturadas ahí.`)) return;

    this.removingId.set(offering.id);
    this.api.delete<void>(`/academic/offerings/${offering.id}`).pipe(
      tap({
        next: () => {
          this.toast.success('Materia quitada.');
          this.refreshTick.update((n) => n + 1);
        },
        error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo quitar la materia.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.removingId.set(null));
  }

  protected triggerAutoEnroll(periodId: string): void {
    this.autoEnrolling.set(true);
    this.api.post('/academic/offerings/auto-enroll', { periodId }).pipe(
      tap({
        next: () => {
          this.toast.success('Alumnos inscritos en sus materias.');
          this.refreshTick.update((n) => n + 1);
        },
        error: () => this.toast.error('No se pudo completar la inscripción automática.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.autoEnrolling.set(false));
  }

  protected triggerPromote(): void {
    const plan = this.promotePlan();
    const fromTerm = this.promoteFromTerm();
    const planLabel = plan === 'Semester' ? 'semestre' : 'cuatrimestre';
    if (
      !confirm(
        `¿Revisar a TODOS los alumnos activos del plan ${plan === 'Semester' ? 'Semestral' : 'Cuatrimestral'} que estén en ${planLabel} ${fromTerm}? Se promoverá de ${planLabel} y se inscribirá automáticamente en sus nuevas materias solo a quien ya aprobó todo lo del actual — al resto se le ignora. No se puede deshacer desde aquí.`,
      )
    ) {
      return;
    }

    this.promoting.set(true);
    this.promoteResult.set(null);
    const body: PromoteStudentsRequestDto = { plan, fromTerm };
    this.api.post<PromoteStudentsResponseDto>('/academic/students/promote', body).pipe(
      tap({
        next: (result) => {
          this.promoteResult.set(result);
          this.toast.success(result.studentsPromoted > 0 ? 'Alumnos promovidos correctamente.' : 'Nadie cumplía todavía — nadie fue promovido.');
          this.refreshTick.update((n) => n + 1);
        },
        error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo completar la promoción de alumnos.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.promoting.set(false));
  }
}
