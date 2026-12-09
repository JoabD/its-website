import { Component, ElementRef, OnInit, computed, inject, input, output, signal, viewChild } from '@angular/core';
import { of } from 'rxjs';
import { catchError, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import {
  GradeMatrixEntryDto,
  GradeMatrixResponseDto,
  GradeMatrixRowDto,
  SaveGradeMatrixRequestDto,
  SaveGradeMatrixResponseDto,
} from '../../../api/schema';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { formatGrade, parseGradeInput, truncatedAverage } from '../../../domain/grades';

type FieldView = {
  readonly subjectId: string;
  readonly name: string;
  readonly code: string;
  readonly text: string;
  readonly savedText: string;
  readonly error: string | null;
  readonly hint: string | null;
  readonly changed: boolean;
  readonly adjusted: boolean;
  readonly notPresented: boolean;
};

/**
 * «Capturar calificaciones» de UN alumno para el término filtrado (ADR-027): la matriz es de solo
 * lectura y este modal es el único lugar de captura manual (la importación por Excel sigue siendo la
 * vía en lote). Mismas reglas que antes en la celda: 0.0–10.0 con un decimal; menos de 7 se
 * registrará como 7.0 (RN-25); vacío = sin cambio. Guarda por el mismo endpoint en lote que la
 * importación (PUT /academic/grades/matrix), que vuelve a validar todo en el servidor.
 */
@Component({
  selector: 'shk-student-grades-dialog',
  imports: [ButtonComponent],
  templateUrl: './student-grades-dialog.component.html',
  styleUrl: './student-grades-dialog.component.css',
})
export class StudentGradesDialogComponent extends SubscriberComponent implements OnInit {
  readonly matrix = input.required<GradeMatrixResponseDto>();
  readonly student = input.required<GradeMatrixRowDto>();
  readonly closed = output<void>();
  readonly saved = output<SaveGradeMatrixResponseDto>();

  private readonly api = inject(ApiClient);
  private readonly firstInput = viewChild<ElementRef<HTMLInputElement>>('firstInput');

  /** Texto tecleado por materia (subjectId → texto). */
  protected readonly drafts = signal<Record<string, string>>({});
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly fields = computed<FieldView[]>(() => {
    const row = this.student();
    const drafts = this.drafts();
    return this.matrix().subjects.map((subject): FieldView => {
      const saved = row.cells.find((c) => c.subjectId === subject.id);
      const savedText = saved?.grade !== null && saved?.grade !== undefined ? formatGrade(saved.grade) : '';
      const text = drafts[subject.id] ?? savedText;
      const parsed = parseGradeInput(text);
      const changed =
        parsed.kind === 'ok' &&
        !(saved?.grade === parsed.stored && (saved.capturedValue ?? saved.grade) === parsed.captured && !saved.notPresented);
      return {
        subjectId: subject.id,
        name: subject.name,
        code: subject.code,
        text,
        savedText,
        error: parsed.kind === 'invalid' ? parsed.message : null,
        hint:
          parsed.kind === 'ok' && parsed.adjusted
            ? `Se registrará como 7.0 (capturado ${formatGrade(parsed.captured)})`
            : parsed.kind === 'empty' && savedText
              ? `Vacío = sin cambio (se conserva ${savedText})`
              : saved?.notPresented && !changed
                ? 'No presentó: 7.0 automático al promover'
                : saved?.isAdjusted && !changed
                  ? `Ajustada a 7.0 (capturado ${formatGrade(saved.capturedValue)})`
                  : null,
        changed,
        adjusted: parsed.kind === 'ok' ? parsed.adjusted : (saved?.isAdjusted ?? false),
        notPresented: !changed && (saved?.notPresented ?? false),
      };
    });
  });

  protected readonly entries = computed<GradeMatrixEntryDto[]>(() =>
    this.fields()
      .filter((f) => f.changed)
      .map((f) => {
        const parsed = parseGradeInput(f.text);
        return { studentId: this.student().studentId, subjectId: f.subjectId, grade: parsed.kind === 'ok' ? parsed.captured : 0 };
      }),
  );

  protected readonly invalidCount = computed(() => this.fields().filter((f) => f.error).length);

  /** Promedio en vivo (RN-28: truncado), con lo tecleado o lo ya registrado. */
  protected readonly average = computed(() => {
    const values = this.fields()
      .map((f) => {
        const parsed = parseGradeInput(f.text);
        return parsed.kind === 'ok' ? parsed.stored : null;
      })
      .filter((v): v is number => v !== null);
    return { value: truncatedAverage(values), count: values.length };
  });

  protected readonly format = formatGrade;

  ngOnInit(): void {
    queueMicrotask(() => {
      this.firstInput()?.nativeElement.focus();
      this.firstInput()?.nativeElement.select();
    });
  }

  protected onInput(subjectId: string, event: Event): void {
    const raw = (event.target as HTMLInputElement).value;
    this.drafts.update((d) => ({ ...d, [subjectId]: raw }));
  }

  protected selectAll(event: FocusEvent): void {
    (event.target as HTMLInputElement).select();
  }

  protected close(): void {
    if (this.saving()) return;
    if (this.entries().length > 0 && !this.confirmDiscard()) return;
    this.closed.emit();
  }

  protected save(): void {
    const entries = this.entries();
    if (entries.length === 0 || this.invalidCount() > 0 || this.saving()) return;
    const data = this.matrix();
    const body: SaveGradeMatrixRequestDto = { modality: data.modality, regionId: data.regionId, plan: data.plan, term: data.term, entries };
    this.error.set(null);
    this.saving.set(true);
    this.subs.sink = this.api
      .put<SaveGradeMatrixResponseDto>('/academic/grades/matrix', body)
      .pipe(
        tap({
          next: (result) => {
            if (result.errors.length > 0) {
              this.error.set(`${result.errors.length} no se pudieron guardar: ${result.errors[0]!.message}`);
              return;
            }
            this.saved.emit(result);
          },
          error: (error) => this.error.set(error?.error?.detail ?? 'No se pudieron guardar las calificaciones.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.saving.set(false));
  }

  private confirmDiscard(): boolean {
    return window.confirm('Tienes calificaciones sin guardar. ¿Descartarlas?');
  }
}
