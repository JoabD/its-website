import { Component, ElementRef, computed, inject, input, output } from '@angular/core';
import { GradeMatrixCellDto, GradeMatrixResponseDto, GradeMatrixRowDto } from '../../../api/schema';
import { formatGrade, parseGradeInput, truncatedAverage } from '../../../domain/grades';

export function cellKey(studentId: string, subjectId: string): string {
  return `${studentId}|${subjectId}`;
}

type CellView = {
  readonly subjectId: string;
  readonly key: string;
  readonly text: string;
  readonly saved: GradeMatrixCellDto | undefined;
  readonly dirty: boolean;
  readonly error: string | null;
  readonly adjusted: boolean;
  readonly notPresented: boolean;
  readonly hint: string | null;
};

type RowView = {
  readonly row: GradeMatrixRowDto;
  readonly cells: CellView[];
  readonly average: number | null;
  readonly graded: number;
};

/**
 * Matriz alumnos × materias tipo hoja de cálculo (ADR-021). Componente de presentación: pinta el
 * valor guardado o el borrador, marca la celda modificada, la ajustada a 7 (RN-25, con el valor
 * capturado en el tooltip — nunca se imprime en documentos) y la "no presentó" (RN-27), y recalcula
 * el promedio truncado (RN-28) en vivo. Enter/↓ y ↑ mueven entre renglones; Tab, entre materias.
 */
@Component({
  selector: 'shk-grade-matrix',
  templateUrl: './grade-matrix.component.html',
  styleUrl: './grade-matrix.component.css',
})
export class GradeMatrixComponent {
  readonly matrix = input.required<GradeMatrixResponseDto>();
  readonly drafts = input.required<Record<string, string>>();
  readonly search = input('');
  readonly cellChange = output<{ studentId: string; subjectId: string; raw: string }>();

  private readonly host = inject(ElementRef<HTMLElement>);

  protected readonly rows = computed<RowView[]>(() => {
    const data = this.matrix();
    const drafts = this.drafts();
    const search = this.search().trim().toLowerCase();

    return data.rows
      .filter(
        (row) =>
          !search ||
          row.fullName.toLowerCase().includes(search) ||
          (row.matricula ?? '').toLowerCase().includes(search) ||
          String(row.enrollmentNumber).includes(search),
      )
      .map((row) => {
        const cells = data.subjects.map((subject): CellView => {
          const key = cellKey(row.studentId, subject.id);
          const saved = row.cells.find((c) => c.subjectId === subject.id);
          const draft = drafts[key];
          if (draft !== undefined) {
            const parsed = parseGradeInput(draft);
            return {
              subjectId: subject.id,
              key,
              text: draft,
              saved,
              dirty: parsed.kind !== 'empty',
              error: parsed.kind === 'invalid' ? parsed.message : null,
              adjusted: parsed.kind === 'ok' && parsed.adjusted,
              notPresented: false,
              hint:
                parsed.kind === 'empty'
                  ? `Vacía = sin cambio (se conserva ${formatGrade(saved?.grade)})`
                  : parsed.kind === 'ok' && parsed.adjusted
                    ? `Se registrará como 7.0 (capturado ${formatGrade(parsed.captured)})`
                    : null,
            };
          }

          return {
            subjectId: subject.id,
            key,
            text: saved?.grade !== null && saved?.grade !== undefined ? formatGrade(saved.grade) : '',
            saved,
            dirty: false,
            error: null,
            adjusted: saved?.isAdjusted ?? false,
            notPresented: saved?.notPresented ?? false,
            hint: saved?.notPresented
              ? 'No presentó: 7.0 automático al promover'
              : saved?.isAdjusted
                ? `Ajustada a 7.0 (capturado ${formatGrade(saved.capturedValue)})`
                : null,
          };
        });

        const values = cells
          .map((cell) => {
            if (!cell.dirty) return cell.saved?.grade ?? null;
            const parsed = parseGradeInput(cell.text);
            return parsed.kind === 'ok' ? parsed.stored : (cell.saved?.grade ?? null);
          })
          .filter((v): v is number => v !== null);

        return { row, cells, average: truncatedAverage(values), graded: values.length };
      });
  });

  protected readonly format = formatGrade;

  protected onInput(studentId: string, subjectId: string, event: Event): void {
    this.cellChange.emit({ studentId, subjectId, raw: (event.target as HTMLInputElement).value });
  }

  protected onKeydown(event: KeyboardEvent, rowIndex: number, colIndex: number): void {
    const delta = event.key === 'Enter' || event.key === 'ArrowDown' ? 1 : event.key === 'ArrowUp' ? -1 : 0;
    if (delta === 0) return;
    event.preventDefault();
    const next = (this.host.nativeElement as HTMLElement).querySelector<HTMLInputElement>(
      `input[data-row="${rowIndex + delta}"][data-col="${colIndex}"]`,
    );
    next?.focus();
    next?.select();
  }

  protected selectAll(event: FocusEvent): void {
    (event.target as HTMLInputElement).select();
  }
}
