import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { combineLatest, of } from 'rxjs';
import { catchError, map, startWith, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import {
  GradeMatrixEntryDto,
  GradeMatrixResponseDto,
  GradeTemplateResponseDto,
  ModalityDto,
  RegionListItemDto,
  SaveGradeMatrixRequestDto,
  SaveGradeMatrixResponseDto,
} from '../../../api/schema';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { downloadBase64, downloadBlob, parseGradeInput, termLabel } from '../../../domain/grades';
import { GradeFilters, GradeFiltersComponent } from './grade-filters.component';
import { GradeMatrixComponent, cellKey } from './grade-matrix.component';
import { GradeImportDialogComponent } from './grade-import-dialog.component';
import { PromoteDialogComponent } from './promote-dialog.component';

type MatrixState = { readonly status: 'idle' } | { readonly status: 'loading' } | { readonly status: 'error'; readonly message: string } | { readonly status: 'ready'; readonly data: GradeMatrixResponseDto };

/**
 * Calificaciones (ADR-021, ADR-026): un grupo = modalidad + región + plan + cuatrimestre/semestre del
 * periodo activo, capturado en una matriz alumnos × materias tipo hoja de cálculo. Sustituye a
 * "Calificar por alumno"/grading-roster. Solo Administrador (ADR-022: los docentes quedan fuera de
 * este flujo de forma temporal). Barra de acciones: plantilla, importar (vista previa + confirmar),
 * Promover (vista previa + confirmar) y boletas masivas del término ya promovido.
 *
 * Contenedor: estado de filtros, borradores de celdas y llamadas HTTP; la presentación vive en
 * componentes pequeños (filtros, matriz, diálogos de importación y promoción).
 */
@Component({
  selector: 'shk-grades',
  imports: [CardComponent, ButtonComponent, GradeFiltersComponent, GradeMatrixComponent, GradeImportDialogComponent, PromoteDialogComponent],
  templateUrl: './grades.component.html',
  styleUrl: './grades.component.css',
})
export class GradesComponent extends SubscriberComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly reloadTick = signal(0);

  protected readonly filters = signal<GradeFilters>({ modality: 'Online', regionId: null, plan: 'Quarterly', term: 1, search: '' });

  /** Borradores por celda ("studentId|subjectId" → texto tecleado). Solo los distintos al valor guardado. */
  protected readonly drafts = signal<Record<string, string>>({});
  protected readonly saving = signal(false);
  protected readonly downloading = signal<'template' | 'bulk' | null>(null);
  protected readonly importOpen = signal(false);
  protected readonly promoteOpen = signal(false);

  protected readonly regions = toSignal(
    toObservable(computed(() => this.filters().modality)).pipe(
      switchMap((modality) =>
        this.api.get<RegionListItemDto[]>('/catalog/regions', { modality }).pipe(catchError(() => of<RegionListItemDto[]>([]))),
      ),
    ),
    { initialValue: [] as RegionListItemDto[] },
  );

  private readonly groupKey = computed(() => {
    const { modality, regionId, plan, term } = this.filters();
    return { modality, regionId, plan, term };
  });

  protected readonly matrixState = toSignal(
    combineLatest([toObservable(this.groupKey), toObservable(this.reloadTick)]).pipe(
      switchMap(([{ modality, regionId, plan, term }]) => {
        if (!regionId) return of<MatrixState>({ status: 'idle' });
        return this.api.get<GradeMatrixResponseDto>('/academic/grades/matrix', { modality, regionId, plan, term }).pipe(
          tap(() => this.drafts.set({})),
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

  /** Celdas con un valor válido y distinto del guardado — lo que "Guardar" mandaría. */
  protected readonly pendingEntries = computed<GradeMatrixEntryDto[]>(() => {
    const data = this.matrix();
    if (!data) return [];
    const entries: GradeMatrixEntryDto[] = [];
    for (const [key, raw] of Object.entries(this.drafts())) {
      const parsed = parseGradeInput(raw);
      if (parsed.kind !== 'ok') continue;
      const [studentId, subjectId] = key.split('|') as [string, string];
      entries.push({ studentId, subjectId, grade: parsed.captured });
    }
    return entries;
  });

  protected readonly invalidCount = computed(() => Object.values(this.drafts()).filter((raw) => parseGradeInput(raw).kind === 'invalid').length);

  protected readonly dirtyCount = computed(() => this.pendingEntries().length);

  protected onFiltersChange(next: GradeFilters): void {
    const current = this.filters();
    const groupChanges = next.modality !== current.modality || next.regionId !== current.regionId || next.plan !== current.plan || next.term !== current.term;
    if (groupChanges && this.dirtyCount() > 0 && !confirm(`Tienes ${this.dirtyCount()} calificaciones sin guardar. ¿Descartarlas?`)) {
      this.filters.set({ ...current }); // fuerza a los filtros a volver a mostrar el grupo actual
      return;
    }

    // Una región que no ofrece la nueva modalidad se limpia (la lista de regiones depende de la modalidad).
    this.filters.set(next.modality !== current.modality ? { ...next, regionId: null } : next);
  }

  protected onCellChange(change: { studentId: string; subjectId: string; raw: string }): void {
    const data = this.matrix();
    if (!data) return;
    const key = cellKey(change.studentId, change.subjectId);
    const saved = data.rows.find((r) => r.studentId === change.studentId)?.cells.find((c) => c.subjectId === change.subjectId);
    const parsed = parseGradeInput(change.raw);

    this.drafts.update((drafts) => {
      const next = { ...drafts };
      // Vacía sobre una celda sin calificación = nada que hacer. Vacía sobre una calificada se
      // conserva como borrador (para que el campo no "regrese" solo), pero no se manda: vacía = sin cambio.
      const unchanged =
        (parsed.kind === 'empty' && (saved?.grade ?? null) === null) ||
        (parsed.kind === 'ok' && saved?.grade === parsed.stored && (saved.capturedValue ?? saved.grade) === parsed.captured && !saved.notPresented);
      if (unchanged) delete next[key];
      else next[key] = change.raw;
      return next;
    });
  }

  protected discard(): void {
    if (this.dirtyCount() > 0 && !confirm('¿Descartar los cambios sin guardar?')) return;
    this.drafts.set({});
  }

  protected save(): void {
    const data = this.matrix();
    const entries = this.pendingEntries();
    if (!data || entries.length === 0) return;
    this.saveEntries(entries, data);
  }

  /** Paso 2 de la importación: las entradas confirmadas en la vista previa van por el mismo camino que la matriz. */
  protected onImportConfirmed(entries: GradeMatrixEntryDto[]): void {
    const data = this.matrix();
    if (!data) return;
    this.importOpen.set(false);
    this.saveEntries(entries, data);
  }

  protected downloadTemplate(): void {
    const { modality, regionId, plan, term } = this.filters();
    if (!regionId) return;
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

  protected downloadBulkReportCards(): void {
    const { modality, regionId, plan, term } = this.filters();
    this.downloading.set('bulk');
    this.subs.sink = this.api
      .getBlob('/academic/report-cards/bulk/pdf', { modality, regionId, plan, term })
      .pipe(
        tap({
          next: (blob) => downloadBlob(blob, `Boletas-${this.termUnitLabel().replace(/\s+/g, '-')}.pdf`),
          error: () => this.toast.error(`Todavía no hay boletas del ${this.termUnitLabel().toLowerCase()} para este grupo: se generan al promover.`),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.downloading.set(null));
  }

  protected onPromoted(): void {
    this.promoteOpen.set(false);
    this.reload();
  }

  private saveEntries(entries: GradeMatrixEntryDto[], data: GradeMatrixResponseDto): void {
    const body: SaveGradeMatrixRequestDto = { modality: data.modality, regionId: data.regionId, term: data.term, plan: data.plan, entries };
    this.saving.set(true);
    this.subs.sink = this.api
      .put<SaveGradeMatrixResponseDto>('/academic/grades/matrix', body)
      .pipe(
        tap({
          next: (result) => {
            const adjusted = result.adjusted > 0 ? ` ${result.adjusted} se registraron como 7.` : '';
            if (result.errors.length > 0) {
              this.toast.error(`Se guardaron ${result.saved}; ${result.errors.length} no se pudieron guardar: ${result.errors[0]!.message}`);
            } else {
              this.toast.success(`Se guardaron ${result.saved} calificaciones.${adjusted}`);
            }
            this.reload();
          },
          error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudieron guardar las calificaciones.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.saving.set(false));
  }

  private reload(): void {
    this.reloadTick.update((n) => n + 1);
  }

  protected modalityValue(): ModalityDto {
    return this.filters().modality;
  }
}
