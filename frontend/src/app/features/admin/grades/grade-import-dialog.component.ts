import { Component, computed, inject, input, output, signal } from '@angular/core';
import { of } from 'rxjs';
import { catchError, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { GradeImportPreviewResponseDto, GradeMatrixEntryDto, ModalityDto, StudyPlanDto } from '../../../api/schema';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { formatGrade } from '../../../domain/grades';

/**
 * Importación por Excel en dos pasos (ADR-021): (1) subir la plantilla → vista previa del servidor
 * (qué se guarda, qué se ajusta a 7, errores por renglón; no escribe nada); (2) "Confirmar" emite
 * las entradas válidas y el contenedor las guarda por el mismo camino que la matriz.
 */
@Component({
  selector: 'shk-grade-import-dialog',
  imports: [ButtonComponent],
  templateUrl: './grade-import-dialog.component.html',
  styleUrl: './grade-import-dialog.component.css',
})
export class GradeImportDialogComponent extends SubscriberComponent {
  readonly modality = input.required<ModalityDto>();
  readonly regionId = input<string | null>(null);
  readonly plan = input.required<StudyPlanDto>();
  readonly term = input.required<number>();
  readonly groupLabel = input('');
  readonly closed = output<void>();
  readonly confirmed = output<GradeMatrixEntryDto[]>();

  private readonly api = inject(ApiClient);

  protected readonly fileName = signal<string | null>(null);
  protected readonly uploading = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly preview = signal<GradeImportPreviewResponseDto | null>(null);
  protected readonly showOnlyIssues = signal(false);

  protected readonly visibleRows = computed(() => {
    const preview = this.preview();
    if (!preview) return [];
    return this.showOnlyIssues() ? preview.rows.filter((r) => r.errors.length > 0 || r.cells.some((c) => c.isAdjusted)) : preview.rows;
  });

  protected readonly format = formatGrade;

  protected onFile(event: Event): void {
    const input = event.target as HTMLInputElement;
    const file = input.files?.[0];
    input.value = '';
    if (!file) return;

    this.fileName.set(file.name);
    this.error.set(null);
    this.preview.set(null);
    this.uploading.set(true);

    const form = new FormData();
    form.append('file', file);
    const query = new URLSearchParams({ modality: this.modality(), plan: this.plan(), term: String(this.term()) });
    const regionId = this.regionId();
    if (regionId) query.set('regionId', regionId); // ADR-027: Virtual sin región
    this.subs.sink = this.api
      .postForm<GradeImportPreviewResponseDto>(`/academic/grades/import/preview?${query.toString()}`, form)
      .pipe(
        tap({
          next: (preview) => this.preview.set(preview),
          error: (error) => this.error.set(error?.error?.detail ?? 'No se pudo leer el archivo.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.uploading.set(false));
  }

  protected confirm(): void {
    const preview = this.preview();
    if (!preview || preview.entries.length === 0) return;
    this.confirmed.emit(preview.entries);
  }

  protected reset(): void {
    this.preview.set(null);
    this.fileName.set(null);
    this.error.set(null);
  }
}
