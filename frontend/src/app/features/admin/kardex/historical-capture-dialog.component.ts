import { Component, computed, inject, input, output, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError, map, startWith, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import {
  CaptureHistoricalTermRequestDto,
  CaptureHistoricalTermResponseDto,
  HistoricalCaptureOptionsDto,
  HistoricalCaptureSubjectDto,
} from '../../../api/schema';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { GRADE_FLOOR, GradeParseResult, formatGrade, parseGradeInput, truncatedAverage } from '../../../domain/grades';

type OptionsState =
  | { readonly status: 'loading' }
  | { readonly status: 'error'; readonly message: string }
  | { readonly status: 'ready'; readonly data: HistoricalCaptureOptionsDto };

interface CaptureRow {
  readonly subject: HistoricalCaptureSubjectDto;
  readonly raw: string;
  readonly parsed: GradeParseResult;
}

/** Igual que el backend (TermReportCard.HistoricalPeriodLabelMaxLength). */
const PERIOD_LABEL_MAX = 80;

/**
 * "Captura histórica" (RN-33, ADR-024) — solo Administrador, desde el Kardex del alumno. Para un
 * término que el alumno cursó ANTES del sistema (anterior a su término actual y sin boleta): se
 * teclea el periodo como texto libre y las calificaciones del currículo de su plan, con las mismas
 * reglas de la matriz (decimales, < 7 ⇒ 7.0 conservando lo capturado, vacío ⇒ 7.0 "no presentó").
 * Guardar congela la boleta marcada como histórica, con folio y QR; no toca el término en curso.
 */
@Component({
  selector: 'shk-historical-capture-dialog',
  imports: [ButtonComponent],
  templateUrl: './historical-capture-dialog.component.html',
  styleUrl: './historical-capture-dialog.component.css',
})
export class HistoricalCaptureDialogComponent extends SubscriberComponent {
  readonly studentId = input.required<string>();
  readonly closed = output<void>();
  readonly captured = output<void>();

  private readonly api = inject(ApiClient);

  protected readonly format = formatGrade;
  protected readonly periodLabelMax = PERIOD_LABEL_MAX;

  protected readonly selectedTerm = signal<number | null>(null);
  protected readonly periodLabel = signal('');
  protected readonly grades = signal<Readonly<Record<string, string>>>({});
  protected readonly acknowledged = signal(false);
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly result = signal<CaptureHistoricalTermResponseDto | null>(null);

  protected readonly optionsState = toSignal(
    toObservable(this.studentId).pipe(
      switchMap((id) =>
        this.api.get<HistoricalCaptureOptionsDto>(`/kardex/${id}/historical-capture`).pipe(
          map((data): OptionsState => ({ status: 'ready', data })),
          catchError((e) => of<OptionsState>({ status: 'error', message: e?.error?.detail ?? 'No se pudieron cargar los términos a capturar.' })),
          startWith<OptionsState>({ status: 'loading' }),
        ),
      ),
    ),
    { initialValue: { status: 'loading' } as OptionsState },
  );

  protected readonly options = computed(() => {
    const state = this.optionsState();
    return state.status === 'ready' ? state.data : null;
  });

  protected readonly loadError = computed(() => {
    const state = this.optionsState();
    return state.status === 'error' ? state.message : null;
  });

  /** El término elegido; por omisión el primero disponible. */
  protected readonly term = computed(() => {
    const terms = this.options()?.terms ?? [];
    return terms.find((t) => t.term === this.selectedTerm()) ?? terms[0] ?? null;
  });

  protected readonly rows = computed<CaptureRow[]>(() => {
    const grades = this.grades();
    return (this.term()?.subjects ?? []).map((subject) => {
      const raw = grades[subject.id] ?? '';
      return { subject, raw, parsed: parseGradeInput(raw) };
    });
  });

  protected readonly invalidCount = computed(() => this.rows().filter((r) => r.parsed.kind === 'invalid').length);
  protected readonly emptyCount = computed(() => this.rows().filter((r) => r.parsed.kind === 'empty').length);
  protected readonly adjustedCount = computed(() => this.rows().filter((r) => r.parsed.kind === 'ok' && r.parsed.adjusted).length);

  /** RN-28: promedio que tendrá la boleta (vacías cuentan como 7.0). */
  protected readonly averagePreview = computed(() =>
    truncatedAverage(this.rows().map((r) => (r.parsed.kind === 'ok' ? r.parsed.stored : GRADE_FLOOR))),
  );

  protected readonly labelError = computed(() => {
    const label = this.periodLabel().trim();
    if (label.length === 0) return 'Escribe el periodo en que se cursó (p. ej. «Enero–Abril 2025»).';
    return label.length > PERIOD_LABEL_MAX ? `Máximo ${PERIOD_LABEL_MAX} caracteres.` : null;
  });

  protected readonly canSave = computed(
    () => !!this.term() && !this.labelError() && this.invalidCount() === 0 && this.acknowledged() && !this.saving(),
  );

  protected selectTerm(value: string): void {
    this.selectedTerm.set(Number(value));
    this.grades.set({});
    this.acknowledged.set(false);
    this.error.set(null);
  }

  protected setGrade(subjectId: string, value: string): void {
    this.grades.update((current) => ({ ...current, [subjectId]: value }));
  }

  protected rowHint(row: CaptureRow): string | null {
    switch (row.parsed.kind) {
      case 'invalid':
        return row.parsed.message;
      case 'empty':
        return 'Se registrará 7.0 · no presentó';
      case 'ok':
        return row.parsed.adjusted ? `Se registrará ${formatGrade(row.parsed.stored)} (capturada ${formatGrade(row.parsed.captured)})` : null;
    }
  }

  protected save(): void {
    const term = this.term();
    if (!term || !this.canSave()) return;

    const body: CaptureHistoricalTermRequestDto = {
      term: term.term,
      periodLabel: this.periodLabel().trim(),
      grades: this.rows().map((r) => ({ subjectId: r.subject.id, grade: r.parsed.kind === 'ok' ? r.parsed.captured : null })),
    };
    this.error.set(null);
    this.saving.set(true);
    this.subs.sink = this.api
      .post<CaptureHistoricalTermResponseDto>(`/kardex/${this.studentId()}/historical-capture`, body)
      .pipe(
        tap({
          next: (result) => this.result.set(result),
          error: (e) => this.error.set(e?.error?.detail ?? 'No se pudo guardar la captura histórica.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.saving.set(false));
  }

  protected finish(): void {
    if (this.result()) this.captured.emit();
    else this.closed.emit();
  }
}
