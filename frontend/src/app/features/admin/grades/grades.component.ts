import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { combineLatest, of } from 'rxjs';
import { catchError, map, startWith, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { AuthStore } from '../../../core/auth/auth.store';
import {
  GradeMatrixEntryDto,
  GradeMatrixResponseDto,
  GradeMatrixRowDto,
  GradeTemplateResponseDto,
  ModalityDto,
  PagedResultDto,
  RegionListItemDto,
  SaveGradeMatrixRequestDto,
  SaveGradeMatrixResponseDto,
  UserListItemDto,
} from '../../../api/schema';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { downloadBase64, downloadBlob, reportCardStatus, termLabel } from '../../../domain/grades';
import { TooltipDirective } from '../../../shared/ui/tooltip/tooltip.directive';
import { EditUserDrawerComponent } from '../users/edit-user-drawer.component';
import { DeleteStudentDialogComponent, DeleteStudentOutcome } from './delete-student-dialog.component';
import { GradeFilters, GradeFiltersComponent } from './grade-filters.component';
import { GradeImportDialogComponent } from './grade-import-dialog.component';
import { GradeMatrixComponent } from './grade-matrix.component';
import { PromoteDialogComponent } from './promote-dialog.component';
import { StudentGradesDialogComponent } from './student-grades-dialog.component';

type MatrixState = { readonly status: 'idle' } | { readonly status: 'loading' } | { readonly status: 'error'; readonly message: string } | { readonly status: 'ready'; readonly data: GradeMatrixResponseDto };

/** Un grupo se puede cargar si es Virtual (ADR-027: sin región, todos los virtuales) o Presencial con región. */
export function canLoadGroup(filters: Pick<GradeFilters, 'modality' | 'regionId'>): boolean {
  return filters.modality === 'Online' || !!filters.regionId;
}

/**
 * Calificaciones (ADR-021, ADR-026, ADR-027): un grupo = modalidad + región (solo Presencial) + plan
 * + cuatrimestre/semestre del periodo activo. La matriz es de solo lectura; cada renglón ofrece, al
 * pasar el mouse, «Capturar calificaciones» (modal por alumno), «Editar alumno» (el mismo panel de
 * Usuarios), «Descargar boleta» (ADR-029: solo si el término está congelado o completo)
 * y «Eliminar alumno» (baja y, si se confirma, borrado). La captura en lote sigue siendo la
 * plantilla de Excel. Barra de acciones: plantilla, importar, boletas masivas y Promover.
 */
@Component({
  selector: 'shk-grades',
  imports: [
    CardComponent,
    ButtonComponent,
    GradeFiltersComponent,
    GradeMatrixComponent,
    GradeImportDialogComponent,
    PromoteDialogComponent,
    StudentGradesDialogComponent,
    DeleteStudentDialogComponent,
    EditUserDrawerComponent,
    TooltipDirective,
  ],
  templateUrl: './grades.component.html',
  styleUrl: './grades.component.css',
})
export class GradesComponent extends SubscriberComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly reloadTick = signal(0);
  private readonly auth = inject(AuthStore);

  /** ADR-038: a regional administrator works only on their region (the server enforces it too). */
  private readonly pinnedRegionId = this.auth.role() === 'RegionalCoordinator' ? (this.auth.user()?.regionId ?? null) : null;

  protected readonly filters = signal<GradeFilters>({ modality: 'Online', regionId: this.pinnedRegionId, plan: 'Quarterly', term: 1, search: '' });

  protected readonly downloading = signal<'template' | 'bulk' | null>(null);
  protected readonly importOpen = signal(false);
  protected readonly promoteOpen = signal(false);
  protected readonly capturingStudent = signal<GradeMatrixRowDto | null>(null);
  protected readonly deletingStudent = signal<GradeMatrixRowDto | null>(null);
  protected readonly editingUser = signal<UserListItemDto | null>(null);
  protected readonly loadingEdit = signal<string | null>(null);
  protected readonly downloadingStudentId = signal<string | null>(null);

  protected readonly regions = toSignal(
    toObservable(computed(() => this.filters().modality)).pipe(
      switchMap((modality) =>
        modality === 'Online'
          ? of<RegionListItemDto[]>([]) // ADR-027: en Virtual no hay selector de región.
          : this.api.get<RegionListItemDto[]>('/catalog/regions', { modality }).pipe(
              map((regions) => (this.pinnedRegionId ? regions.filter((r) => r.id === this.pinnedRegionId) : regions)),
              catchError(() => of<RegionListItemDto[]>([])),
            ),
      ),
    ),
    { initialValue: [] as RegionListItemDto[] },
  );

  private readonly groupKey = computed(() => {
    const { modality, regionId, plan, term } = this.filters();
    return { modality, regionId: modality === 'Online' ? null : regionId, plan, term };
  });

  protected readonly matrixState = toSignal(
    combineLatest([toObservable(this.groupKey), toObservable(this.reloadTick)]).pipe(
      switchMap(([group]) => {
        if (!canLoadGroup(group)) return of<MatrixState>({ status: 'idle' });
        return this.api.get<GradeMatrixResponseDto>('/academic/grades/matrix', group).pipe(
          map((data): MatrixState => ({ status: 'ready', data })),
          catchError((error) => of<MatrixState>({ status: 'error', message: error?.error?.detail ?? 'No se pudo cargar el grupo.' })),
          startWith<MatrixState>({ status: 'loading' }),
        );
      }),
    ),
    { initialValue: { status: 'idle' } as MatrixState },
  );

  protected readonly matrix = computed(() => {
    const state = this.matrixState();
    return state.status === 'ready' ? state.data : null;
  });

  protected readonly errorMessage = computed(() => {
    const state = this.matrixState();
    return state.status === 'error' ? state.message : '';
  });

  protected readonly termUnitLabel = computed(() => termLabel(this.filters().plan, this.filters().term));

  protected onFiltersChange(next: GradeFilters): void {
    const current = this.filters();
    // Una región que no ofrece la nueva modalidad se limpia (la lista de regiones depende de la modalidad).
    this.filters.set(next.modality !== current.modality ? { ...next, regionId: null } : next);
  }

  /** Paso 2 de la importación: las entradas confirmadas en la vista previa se guardan en lote. */
  protected onImportConfirmed(entries: GradeMatrixEntryDto[]): void {
    const data = this.matrix();
    if (!data) return;
    this.importOpen.set(false);
    const body: SaveGradeMatrixRequestDto = { modality: data.modality, regionId: data.regionId, term: data.term, plan: data.plan, entries };
    this.subs.sink = this.api
      .put<SaveGradeMatrixResponseDto>('/academic/grades/matrix', body)
      .pipe(
        tap({
          next: (result) => this.notifySaved(result),
          error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudieron guardar las calificaciones.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.reload());
  }

  protected onStudentGradesSaved(result: SaveGradeMatrixResponseDto): void {
    this.capturingStudent.set(null);
    this.notifySaved(result);
    this.reload();
  }

  /** «Editar alumno»: reutiliza el panel de Usuarios, que necesita el renglón completo (correo y teléfono). */
  protected editStudent(row: GradeMatrixRowDto): void {
    if (this.loadingEdit()) return;
    this.loadingEdit.set(row.studentId);
    this.subs.sink = this.api
      .get<PagedResultDto<UserListItemDto>>('/users', { role: 'Student', search: escapeRegex(row.fullName), pageSize: 50 })
      .pipe(
        map((page) => page.items.find((u) => u.id === row.studentId) ?? null),
        catchError(() => of(null)),
      )
      .subscribe((user) => {
        this.loadingEdit.set(null);
        if (!user) {
          this.toast.error('No se pudo abrir el alumno. Intenta desde Alumnos.');
          return;
        }
        this.editingUser.set(user);
      });
  }

  /** ADR-029: la congelada si existe; si no, solo con todas las calificaciones (se emite con folio + QR). */
  protected downloadStudentReportCard(row: GradeMatrixRowDto): void {
    const data = this.matrix();
    if (this.downloadingStudentId() || !data) return;
    const status = reportCardStatus(row, data.subjects);
    if (!status.ready) {
      this.toast.error(`No se puede descargar la boleta de ${row.fullName}. ${status.message}.`);
      return;
    }
    const { plan, term } = this.filters();
    this.downloadingStudentId.set(row.studentId);
    this.subs.sink = this.api
      .getBlob(`/academic/students/${encodeURIComponent(row.studentId)}/report-card/pdf`, { plan, term })
      .pipe(
        tap({
          next: (blob) =>
            downloadBlob(blob, `Boleta-${row.matricula ?? row.enrollmentNumber}-${this.termUnitLabel().replace(/\s+/g, '-')}.pdf`.replace(/\//g, '-')),
          error: () => this.toast.error(`No se pudo generar la boleta de ${row.fullName}.`),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.downloadingStudentId.set(null));
  }

  protected onStudentDeleted(outcome: DeleteStudentOutcome): void {
    const name = this.deletingStudent()?.fullName ?? 'El alumno';
    this.deletingStudent.set(null);
    this.toast.success(outcome === 'deleted' ? `${name} fue eliminado.` : `${name} fue dado de baja.`);
    this.reload();
  }

  protected downloadTemplate(): void {
    const { modality, regionId, plan, term } = this.groupKey();
    if (!canLoadGroup({ modality, regionId })) return;
    this.downloading.set('template');
    this.subs.sink = this.api
      .get<GradeTemplateResponseDto>('/academic/grades/template', { modality, regionId, plan, term })
      .pipe(
        tap({
          next: (file) => downloadBase64(file.contentBase64, file.fileName, 'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet'),
          error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo generar la plantilla.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.downloading.set(null));
  }

  /**
   * ADR-029: solo entran los alumnos con el término congelado o completo. Los demás se omiten y se
   * avisa quiénes; si no queda ninguno, se explica en lugar de descargar un PDF vacío.
   */
  protected downloadBulkReportCards(): void {
    const data = this.matrix();
    if (!data) return;
    const { modality, regionId, plan, term } = this.groupKey();
    const skipped = data.rows.filter((row) => !reportCardStatus(row, data.subjects).ready);
    if (data.rows.length > 0 && skipped.length === data.rows.length) {
      this.toast.error(
        `Ningún alumno de este grupo tiene todas sus calificaciones del ${this.termUnitLabel().toLowerCase()}. Captúralas para poder descargar las boletas.`,
      );
      return;
    }
    this.downloading.set('bulk');
    this.subs.sink = this.api
      .getBlob('/academic/report-cards/bulk/pdf', { modality, regionId, plan, term })
      .pipe(
        tap({
          next: (blob) => {
            downloadBlob(blob, `Boletas-${this.termUnitLabel().replace(/\s+/g, '-')}.pdf`);
            if (skipped.length > 0) this.toast.info(skippedMessage(skipped.map((row) => row.fullName)));
          },
          error: (error) => this.toast.error(error?.error?.detail ?? `No hay boletas del ${this.termUnitLabel().toLowerCase()} para este grupo.`),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.downloading.set(null));
  }

  protected onPromoted(): void {
    this.promoteOpen.set(false);
    this.reload();
  }

  protected reload(): void {
    this.reloadTick.update((n) => n + 1);
  }

  protected modalityValue(): ModalityDto {
    return this.filters().modality;
  }

  private notifySaved(result: SaveGradeMatrixResponseDto): void {
    const adjusted = result.adjusted > 0 ? ` ${result.adjusted} se registraron como 7.` : '';
    if (result.errors.length > 0) {
      this.toast.error(`Se guardaron ${result.saved}; ${result.errors.length} no se pudieron guardar: ${result.errors[0]!.message}`);
    } else {
      this.toast.success(`Se guardaron ${result.saved} calificaciones.${adjusted}`);
    }
  }
}

/** "Se omitieron 3 alumnos con calificaciones pendientes: Ana, Beto, Carla y 2 más." */
export function skippedMessage(names: readonly string[]): string {
  const shown = names.slice(0, 4).join(', ');
  const more = names.length > 4 ? ` y ${names.length - 4} más` : '';
  const verb = names.length === 1 ? 'Se omitió' : 'Se omitieron';
  const who = names.length === 1 ? 'alumno' : 'alumnos';
  return `${verb} ${names.length} ${who} con calificaciones pendientes: ${shown}${more}.`;
}

/** La búsqueda de /users es una expresión regular sobre el nombre: se escapan sus caracteres especiales. */
function escapeRegex(text: string): string {
  return text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
}
