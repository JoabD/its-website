import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { ActivatedRoute } from '@angular/router';
import { combineLatest, of } from 'rxjs';
import { catchError, map, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import {
  CurrentPeriodResponseDto,
  EnrollmentRowDto,
  GradeEntryDto,
  GradeImportTemplateResponseDto,
  ImportGradesResponseDto,
  ImportStudentGradesResponseDto,
  OfferingListItemDto,
  PagedResultDto,
  PromoteStudentResponseDto,
  RecordGradesBatchResponseDto,
  RecordStudentGradesBatchResponseDto,
  RegionListItemDto,
  StudentGradingSummaryRowDto,
  StudentOfferingRowDto,
  StudentSubjectGradeEntryDto,
  StudyPlanDto,
  UserListItemDto,
} from '../../../api/schema';
import { STUDY_PLAN_LABELS } from '../../../domain/models';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { BadgeComponent } from '../../../shared/ui/badge/badge.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';

const PASSING_GRADE = 7;

/**
 * RN-16: captura de calificaciones (0-10). Dos vías, tal como se pidió: manual por grupo (guardado
 * en lote, "Guardar todos los cambios") e importación por Excel (una plantilla cubre TODAS las
 * materias de un cuatrimestre/semestre+región a la vez — plan de control escolar / Kardex, fase 2).
 * El campo de captura manual sigue aceptando decimales (step 0.1) a propósito: se decidió no
 * tocar ese comportamiento existente aunque el valor real que se guarda sea entero 0-10.
 */
@Component({
  selector: 'shk-grades',
  imports: [FormsModule, CardComponent, ButtonComponent, BadgeComponent],
  templateUrl: './grades.component.html',
  styleUrl: './grades.component.css',
})
export class GradesComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly route = inject(ActivatedRoute);

  protected readonly selectedOfferingId = signal('');
  private readonly refreshTick = signal(0);
  protected readonly draftGrades = signal<Record<string, number | null>>({});
  protected readonly dirtyIds = signal<Set<string>>(new Set());
  protected readonly savingBatch = signal(false);

  // --- "Calificar por alumno" (2026-10, pedido explícito del cliente; rediseño 2026-10 de tabla +
  // filtros + panel lateral, tras feedback real de que el dropdown no era intuitivo y no explicaba
  // por qué un alumno salía sin materias) ---
  protected readonly studentSearchText = signal('');
  protected readonly rosterRegion = signal('Todas');
  protected readonly rosterPlan = signal('Todos');
  protected readonly rosterTerm = signal('Todos');
  protected readonly selectedStudentId = signal('');
  protected readonly drawerOpen = signal(false);
  protected readonly studentDraftGrades = signal<Record<string, number | null>>({});
  protected readonly studentDirtyIds = signal<Set<string>>(new Set());
  protected readonly savingStudentBatch = signal(false);
  private readonly studentRefreshTick = signal(0);
  private readonly rosterRefreshTick = signal(0);

  // Bulk Assignment por alumno vía Excel (2026-10, pedido explícito del cliente, además del Bulk
  // Assignment por grupo que ya existía).
  protected readonly downloadingStudentTemplate = signal(false);
  protected readonly studentImportFile = signal<File | null>(null);
  protected readonly studentImportFileName = signal<string | null>(null);
  protected readonly studentImporting = signal(false);
  protected readonly studentImportResult = signal<ImportStudentGradesResponseDto | null>(null);
  protected readonly studentImportError = signal<string | null>(null);

  // "Avanzar de cuatrimestre/semestre" por alumno (2026-10, pedido explícito del cliente:
  // "debemos habilitar eso de la promoción por alumno").
  protected readonly promotingStudent = signal(false);
  protected readonly promoteStudentResult = signal<PromoteStudentResponseDto | null>(null);

  protected readonly importPlan = signal<StudyPlanDto>('Quarterly');
  protected readonly importTerm = signal(1);
  protected readonly importRegionId = signal('');
  protected readonly downloadingTemplate = signal(false);
  protected readonly selectedFile = signal<File | null>(null);
  protected readonly selectedFileName = signal<string | null>(null);
  protected readonly importing = signal(false);
  protected readonly importResult = signal<ImportGradesResponseDto | null>(null);
  protected readonly importError = signal<string | null>(null);

  protected readonly regions = toSignal(
    this.api.get<RegionListItemDto[]>('/catalog/regions').pipe(catchError(() => of<RegionListItemDto[]>([]))),
    { initialValue: [] as RegionListItemDto[] },
  );

  private readonly currentPeriod = toSignal(
    this.api.get<CurrentPeriodResponseDto>('/academic/periods/current').pipe(catchError(() => of<CurrentPeriodResponseDto | null>(null))),
    { initialValue: null as CurrentPeriodResponseDto | null },
  );

  protected readonly offerings = toSignal(
    toObservable(this.currentPeriod).pipe(
      switchMap((period) => {
        if (!period) return of<OfferingListItemDto[]>([]);
        return this.api.get<OfferingListItemDto[]>('/academic/offerings', { periodId: period.id }).pipe(
          catchError(() => of<OfferingListItemDto[]>([])),
        );
      }),
    ),
    { initialValue: [] as OfferingListItemDto[] },
  );

  protected readonly enrollments = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() => {
        const offeringId = this.selectedOfferingId();
        if (!offeringId) return of<EnrollmentRowDto[]>([]);
        return this.api.get<EnrollmentRowDto[]>(`/academic/offerings/${offeringId}/enrollments`).pipe(
          tap((rows) => {
            const drafts: Record<string, number | null> = {};
            for (const row of rows) drafts[row.studentId] = row.grade;
            this.draftGrades.set(drafts);
            this.dirtyIds.set(new Set());
          }),
          catchError(() => of<EnrollmentRowDto[]>([])),
        );
      }),
    ),
    { initialValue: [] as EnrollmentRowDto[] },
  );

  /** Reusa rosterRefreshTick (2026-10): tras "Avanzar de cuatrimestre/semestre", el alumno cambió
   * de término — la tabla debe reflejarlo sin que el usuario tenga que recargar la página. */
  protected readonly allStudents = toSignal(
    toObservable(this.rosterRefreshTick).pipe(
      switchMap(() =>
        this.api
          .get<PagedResultDto<UserListItemDto>>('/users', { role: 'Student', pageSize: 500 })
          .pipe(catchError(() => of<PagedResultDto<UserListItemDto>>({ items: [], page: 1, pageSize: 500, totalItems: 0, totalPages: 0 }))),
      ),
    ),
    { initialValue: null },
  );

  /** Avance de materias calificadas por alumno en el periodo activo — una sola llamada para toda la
   * tabla (evita N+1). Un alumno que no aparece aquí no tiene ninguna materia asignada todavía. */
  protected readonly gradingRosterMap = toSignal(
    combineLatest([toObservable(this.currentPeriod), toObservable(this.rosterRefreshTick)]).pipe(
      switchMap(([period]) => {
        if (!period) return of<Record<string, { total: number; graded: number }>>({});
        return this.api.get<StudentGradingSummaryRowDto[]>('/academic/grading-roster', { periodId: period.id }).pipe(
          map((rows) => {
            const byStudent: Record<string, { total: number; graded: number }> = {};
            for (const row of rows) byStudent[row.studentId] = { total: row.totalSubjects, graded: row.gradedSubjects };
            return byStudent;
          }),
          catchError(() => of<Record<string, { total: number; graded: number }>>({})),
        );
      }),
    ),
    { initialValue: {} as Record<string, { total: number; graded: number }> },
  );

  protected readonly regionOptions = computed(() => {
    const items = this.allStudents()?.items ?? [];
    const names = new Set<string>();
    for (const student of items) {
      if (student.regionName) names.add(student.regionName);
    }
    return [...names].sort((a, b) => a.localeCompare(b));
  });

  protected readonly rosterRows = computed(() => {
    const items = this.allStudents()?.items ?? [];
    const progress = this.gradingRosterMap();
    const region = this.rosterRegion();
    const plan = this.rosterPlan();
    const term = this.rosterTerm();
    const search = this.studentSearchText().trim().toLowerCase();

    return items
      .filter((student) => {
        if (region !== 'Todas' && student.regionName !== region) return false;
        if (plan !== 'Todos' && student.plan !== plan) return false;
        if (term !== 'Todos' && String(student.currentTerm ?? '') !== term) return false;
        if (search && !student.fullName.toLowerCase().includes(search) && !String(student.enrollmentNumber).includes(search)) return false;
        return true;
      })
      .map((student) => {
        const summary = progress[student.id];
        const total = summary?.total ?? 0;
        const graded = summary?.graded ?? 0;
        return {
          id: student.id,
          fullName: student.fullName,
          enrollmentNumber: student.enrollmentNumber,
          regionName: student.regionName ?? '—',
          planLabel: student.plan ? STUDY_PLAN_LABELS[student.plan] : '—',
          termLabel: student.currentTerm ?? '—',
          total,
          graded,
          hasSubjects: total > 0,
        };
      })
      .sort((a, b) => a.fullName.localeCompare(b.fullName));
  });

  protected readonly selectedStudentInfo = computed(() => {
    const items = this.allStudents()?.items ?? [];
    const student = items.find((s) => s.id === this.selectedStudentId());
    if (!student) return null;
    return {
      fullName: student.fullName,
      enrollmentNumber: student.enrollmentNumber,
      regionName: student.regionName ?? '—',
      planLabel: student.plan ? STUDY_PLAN_LABELS[student.plan] : '—',
      termLabel: student.currentTerm ?? '—',
    };
  });

  protected readonly studentOfferings = toSignal(
    toObservable(this.studentRefreshTick).pipe(
      switchMap(() => {
        const studentId = this.selectedStudentId();
        const periodId = this.currentPeriod()?.id;
        if (!studentId || !periodId) return of<StudentOfferingRowDto[]>([]);
        return this.api.get<StudentOfferingRowDto[]>(`/academic/students/${studentId}/offerings`, { periodId }).pipe(
          tap((rows) => {
            const drafts: Record<string, number | null> = {};
            for (const row of rows) {
              if (row.offeringId) drafts[row.offeringId] = row.grade;
            }
            this.studentDraftGrades.set(drafts);
            this.studentDirtyIds.set(new Set());
          }),
          catchError(() => of<StudentOfferingRowDto[]>([])),
        );
      }),
    ),
    { initialValue: [] as StudentOfferingRowDto[] },
  );

  /** Al menos una materia del currículo del alumno todavía sin oferta/profesor (RN pedida por el
   * cliente, 2026-10: esas materias ahora SÍ aparecen en la lista, pero no se pueden calificar). */
  protected readonly hasPendingStudentSubjects = computed(() => this.studentOfferings().some((row) => !row.offeringId));

  /** Al menos una materia con oferta real — es la única cosa que la plantilla de Excel por alumno
   * puede cubrir, así que el botón de descarga se deshabilita si no hay ninguna. */
  protected readonly hasGradableStudentSubjects = computed(() => this.studentOfferings().some((row) => !!row.offeringId));

  protected readonly groupAverage = computed(() => {
    const values = Object.values(this.draftGrades()).filter((v): v is number => v !== null && v !== undefined && !Number.isNaN(v));
    if (values.length === 0) return null;
    return (values.reduce((a, b) => a + b, 0) / values.length).toFixed(1);
  });

  protected readonly approvedCount = computed(
    () => Object.values(this.draftGrades()).filter((v) => v !== null && v !== undefined && v >= PASSING_GRADE).length,
  );

  protected readonly pendingCount = computed(() => this.enrollments().length - this.approvedCount());

  constructor() {
    this.route.queryParamMap.subscribe((params) => {
      const offeringId = params.get('offeringId');
      if (offeringId) this.selectOffering(offeringId);
    });
  }

  protected selectOffering(offeringId: string): void {
    this.selectedOfferingId.set(offeringId);
    this.refreshTick.update((n) => n + 1);
  }

  protected onGradeChange(studentId: string, value: number | null): void {
    this.draftGrades.update((drafts) => ({ ...drafts, [studentId]: value }));
    this.dirtyIds.update((ids) => new Set(ids).add(studentId));
  }

  protected statusFor(value: number | null | undefined): { tone: 'success' | 'danger' | 'warning'; label: string } | null {
    if (value === null || value === undefined || Number.isNaN(value)) return { tone: 'warning', label: 'Sin calificar' };
    return value >= PASSING_GRADE ? { tone: 'success', label: 'Aprobada' } : { tone: 'danger', label: 'No aprobada' };
  }

  protected openStudentDrawer(studentId: string): void {
    this.selectedStudentId.set(studentId);
    this.drawerOpen.set(true);
    this.studentImportFile.set(null);
    this.studentImportFileName.set(null);
    this.studentImportResult.set(null);
    this.studentImportError.set(null);
    this.promoteStudentResult.set(null);

    // "No importa por ahora solo un administrador lo hará... necesitamos que se pueda calificar a
    // los alumnos" (2026-10): antes de traer las materias del alumno, crea (idempotente) las
    // ofertas "pendientes" (sin profesor) que falten para su currículo actual, para que el campo de
    // calificación quede habilitado de inmediato — ver EnsureStudentOfferingsCommand. Si falla (p.
    // ej. no es Administrador, o no hay periodo activo), igual se refresca: el fallback de
    // GetStudentOfferingsQuery sigue mostrando esas materias como "Sin profesor asignado".
    const periodId = this.currentPeriod()?.id;
    if (periodId) {
      this.api.post(`/academic/students/${studentId}/ensure-offerings`, { periodId }).pipe(
        catchError(() => of(null)),
      ).subscribe(() => this.studentRefreshTick.update((n) => n + 1));
    } else {
      this.studentRefreshTick.update((n) => n + 1);
    }
  }

  protected closeDrawer(): void {
    this.drawerOpen.set(false);
  }

  protected promoteStudent(): void {
    const studentId = this.selectedStudentId();
    if (!studentId || this.promotingStudent()) return;

    this.promotingStudent.set(true);
    this.promoteStudentResult.set(null);
    this.api.post<PromoteStudentResponseDto>(`/academic/students/${studentId}/promote`, {}).pipe(
      tap({
        next: (result) => {
          this.promoteStudentResult.set(result);
          if (result.promoted) {
            this.toast.success(result.graduated ? 'Alumno egresado.' : 'Alumno avanzado al siguiente cuatrimestre/semestre.');
            // El alumno cambió de término: refresca su lista (plan/término en la tabla), el avance
            // de materias de la tabla, y su propia ficha (ahora con el currículo del nuevo término).
            this.rosterRefreshTick.update((n) => n + 1);
            this.studentRefreshTick.update((n) => n + 1);
          }
        },
        error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo promover al alumno.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.promotingStudent.set(false));
  }

  protected onStudentGradeChange(offeringId: string, value: number | null): void {
    this.studentDraftGrades.update((drafts) => ({ ...drafts, [offeringId]: value }));
    this.studentDirtyIds.update((ids) => new Set(ids).add(offeringId));
  }

  protected saveStudentGrades(): void {
    const studentId = this.selectedStudentId();
    const periodId = this.currentPeriod()?.id;
    const drafts = this.studentDraftGrades();
    const grades: StudentSubjectGradeEntryDto[] = [...this.studentDirtyIds()]
      .filter((id) => drafts[id] !== null && drafts[id] !== undefined)
      .map((id) => ({ offeringId: id, grade: Math.round(drafts[id] as number) }));

    if (!studentId || !periodId || grades.length === 0) return;

    this.savingStudentBatch.set(true);
    this.api
      .put<RecordStudentGradesBatchResponseDto>(`/academic/offerings/students/${studentId}/grades`, { periodId, grades })
      .pipe(
        tap({
          next: (result) => {
            this.toast.success(`${result.saved} calificación(es) guardada(s).`);
            if (result.errors.length > 0) {
              this.toast.error(`${result.errors.length} no se pudieron guardar.`);
            }
            this.studentDirtyIds.set(new Set());
            this.studentRefreshTick.update((n) => n + 1);
            this.rosterRefreshTick.update((n) => n + 1);
          },
          error: () => this.toast.error('No se pudieron guardar las calificaciones.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.savingStudentBatch.set(false));
  }

  protected downloadStudentTemplate(): void {
    const studentId = this.selectedStudentId();
    const periodId = this.currentPeriod()?.id;
    if (!studentId || !periodId) return;

    this.downloadingStudentTemplate.set(true);
    this.api
      .get<GradeImportTemplateResponseDto>(`/academic/students/${studentId}/grades/import/template`, { periodId })
      .pipe(
        map((response) => ({ ok: true as const, response })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.downloadingStudentTemplate.set(false);
        if (!result.ok) {
          this.toast.error(result.error?.error?.detail ?? 'No se pudo descargar la plantilla.');
          return;
        }
        this.downloadFile(
          result.response.contentBase64,
          result.response.fileName,
          'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
        );
      });
  }

  protected onStudentFileSelected(files: FileList | null): void {
    const file = files?.item(0) ?? null;
    this.studentImportFile.set(file);
    this.studentImportFileName.set(file?.name ?? null);
    this.studentImportResult.set(null);
    this.studentImportError.set(null);
  }

  protected submitStudentImport(): void {
    const file = this.studentImportFile();
    const studentId = this.selectedStudentId();
    const periodId = this.currentPeriod()?.id;
    if (!file || !studentId || !periodId) return;

    this.studentImportError.set(null);
    this.studentImportResult.set(null);
    this.studentImporting.set(true);

    const formData = new FormData();
    formData.append('file', file);
    const params = new URLSearchParams({ periodId });

    this.api
      .postForm<ImportStudentGradesResponseDto>(`/academic/students/${studentId}/grades/import?${params.toString()}`, formData)
      .pipe(
        map((response) => ({ ok: true as const, response })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.studentImporting.set(false);
        if (!result.ok) {
          this.studentImportError.set(result.error?.error?.detail ?? 'No se pudo importar el archivo.');
          return;
        }
        this.studentImportResult.set(result.response);
        this.studentImportFile.set(null);
        this.studentImportFileName.set(null);
        if (result.response.importedCells > 0) {
          this.toast.success(`${result.response.importedCells} calificación(es) importada(s).`);
          this.studentRefreshTick.update((n) => n + 1);
          this.rosterRefreshTick.update((n) => n + 1);
        }
        if (result.response.errors.length > 0) {
          this.toast.error(`${result.response.errors.length} celda(s) con error — revisa el detalle.`);
        }
      });
  }

  protected saveAll(): void {
    const offeringId = this.selectedOfferingId();
    const drafts = this.draftGrades();
    const grades: GradeEntryDto[] = [...this.dirtyIds()]
      .filter((id) => drafts[id] !== null && drafts[id] !== undefined)
      .map((id) => ({ studentId: id, grade: Math.round(drafts[id] as number) }));

    if (grades.length === 0) return;

    this.savingBatch.set(true);
    this.api.put<RecordGradesBatchResponseDto>(`/academic/offerings/${offeringId}/enrollments/grades`, { grades }).pipe(
      tap({
        next: (result) => {
          this.toast.success(`${result.saved} calificación(es) guardada(s).`);
          if (result.errors.length > 0) {
            this.toast.error(`${result.errors.length} no se pudieron guardar.`);
          }
          this.dirtyIds.set(new Set());
          this.refreshTick.update((n) => n + 1);
        },
        error: () => this.toast.error('No se pudieron guardar los cambios.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.savingBatch.set(false));
  }

  protected downloadTemplate(): void {
    if (!this.importRegionId()) return;

    this.downloadingTemplate.set(true);
    this.api
      .get<GradeImportTemplateResponseDto>('/academic/grades/import/template', {
        periodId: this.currentPeriod()?.id ?? '',
        plan: this.importPlan(),
        termNumber: this.importTerm(),
        regionId: this.importRegionId(),
      })
      .pipe(
        map((response) => ({ ok: true as const, response })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.downloadingTemplate.set(false);
        if (!result.ok) {
          this.toast.error(result.error?.error?.detail ?? 'No se pudo descargar la plantilla.');
          return;
        }
        this.downloadFile(
          result.response.contentBase64,
          result.response.fileName,
          'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
        );
      });
  }

  protected onFileSelected(files: FileList | null): void {
    const file = files?.item(0) ?? null;
    this.selectedFile.set(file);
    this.selectedFileName.set(file?.name ?? null);
    this.importResult.set(null);
    this.importError.set(null);
  }

  protected submitImport(): void {
    const file = this.selectedFile();
    if (!file || !this.importRegionId()) return;

    this.importError.set(null);
    this.importResult.set(null);
    this.importing.set(true);

    const formData = new FormData();
    formData.append('file', file);

    const params = new URLSearchParams({
      periodId: this.currentPeriod()?.id ?? '',
      plan: this.importPlan(),
      termNumber: String(this.importTerm()),
      regionId: this.importRegionId(),
    });

    this.api
      .postForm<ImportGradesResponseDto>(`/academic/grades/import?${params.toString()}`, formData)
      .pipe(
        map((response) => ({ ok: true as const, response })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.importing.set(false);
        if (!result.ok) {
          this.importError.set(result.error?.error?.detail ?? 'No se pudo importar el archivo.');
          return;
        }
        this.importResult.set(result.response);
        if (result.response.importedCells > 0) {
          this.toast.success(`${result.response.importedCells} calificación(es) importada(s).`);
          this.refreshTick.update((n) => n + 1);
        }
        if (result.response.errors.length > 0) {
          this.toast.error(`${result.response.errors.length} celda(s) con error — revisa el detalle.`);
        }
      });
  }

  private downloadFile(base64: string, fileName: string, contentType: string): void {
    const bytes = atob(base64);
    const buffer = new Uint8Array(bytes.length);
    for (let i = 0; i < bytes.length; i++) {
      buffer[i] = bytes.charCodeAt(i);
    }
    const blob = new Blob([buffer], { type: contentType });
    const url = URL.createObjectURL(blob);
    const link = document.createElement('a');
    link.href = url;
    link.download = fileName;
    link.click();
    URL.revokeObjectURL(url);
  }
}
