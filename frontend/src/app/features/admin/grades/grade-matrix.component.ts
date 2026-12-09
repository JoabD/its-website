import { Component, computed, input, output } from '@angular/core';
import { PaginatorComponent } from '../../../shared/ui/paginator/paginator.component';
import { createPager } from '../../../shared/ui/paginator/pager';
import { TooltipDirective } from '../../../shared/ui/tooltip/tooltip.directive';
import { GradeMatrixCellDto, GradeMatrixResponseDto, GradeMatrixRowDto } from '../../../api/schema';
import { formatGrade, reportCardStatus } from '../../../domain/grades';

type CellView = {
  readonly subjectId: string;
  readonly text: string;
  readonly pending: boolean;
  readonly adjusted: boolean;
  readonly notPresented: boolean;
  readonly hint: string;
};

type RowView = {
  readonly row: GradeMatrixRowDto;
  readonly cells: CellView[];
  readonly reportCardReady: boolean;
  readonly reportCardHint: string;
};

/**
 * Matriz alumnos × materias (ADR-021), de SOLO LECTURA desde ADR-027: cada celda muestra la
 * calificación registrada (o «Pend.» si aún no hay), con los marcadores de ajustada a 7 (RN-25,
 * valor capturado en el tooltip — nunca se imprime) y «no presentó» (RN-27), y el promedio
 * truncado que calcula el servidor (RN-28). La captura se hace por alumno, con el modal que abre la
 * acción «Capturar calificaciones» de cada renglón (estilo Gmail: aparece al pasar el mouse, con el
 * foco del teclado o siempre en pantallas táctiles), o en lote con la importación por Excel.
 * ADR-028/ADR-029: cuarta acción «Descargar boleta» — disponible si el término ya está congelado o
 * si el alumno tiene TODAS las calificaciones; si no, deshabilitada con un tooltip que dice cuáles
 * faltan. Iconos de trazo propios y tooltips de `TooltipDirective` en lugar de `title`.
 * ADR-031: paginación de 10 alumnos por página (en el cliente: el grupo ya viene filtrado); vuelve a
 * la página 1 cuando cambian el grupo o la búsqueda.
 */
@Component({
  selector: 'shk-grade-matrix',
  imports: [TooltipDirective, PaginatorComponent],
  templateUrl: './grade-matrix.component.html',
  styleUrl: './grade-matrix.component.css',
})
export class GradeMatrixComponent {
  readonly matrix = input.required<GradeMatrixResponseDto>();
  readonly search = input('');
  readonly captureGrades = output<GradeMatrixRowDto>();
  readonly editStudent = output<GradeMatrixRowDto>();
  readonly downloadReportCard = output<GradeMatrixRowDto>();
  /** Alumno cuya boleta se está descargando (muestra el indicador en su botón). */
  readonly downloadingStudentId = input<string | null>(null);
  readonly deleteStudent = output<GradeMatrixRowDto>();

  private readonly filteredRows = computed<RowView[]>(() => {
    const data = this.matrix();
    const search = this.search().trim().toLowerCase();

    return data.rows
      .filter(
        (row) =>
          !search ||
          row.fullName.toLowerCase().includes(search) ||
          (row.matricula ?? '').toLowerCase().includes(search) ||
          String(row.enrollmentNumber).includes(search),
      )
      .map((row) => ({
        row,
        cells: data.subjects.map((subject) => cellView(subject.id, subject.name, row.cells.find((c) => c.subjectId === subject.id))),
        ...reportCardView(row, data),
      }));
  });

  /** ADR-031/034: 10 por página; vuelve a la 1 cuando cambian el grupo o la búsqueda. */
  protected readonly pager = createPager(() => this.filteredRows(), () => [this.matrix(), this.search()]);
  protected readonly rows = this.pager.rows;

  protected readonly format = formatGrade;
}

function reportCardView(row: GradeMatrixRowDto, data: GradeMatrixResponseDto): Pick<RowView, 'reportCardReady' | 'reportCardHint'> {
  const status = reportCardStatus(row, data.subjects);
  return status.ready
    ? { reportCardReady: true, reportCardHint: `Descargar boleta del ${data.termLabel.toLowerCase()}` }
    : { reportCardReady: false, reportCardHint: status.message };
}

function cellView(subjectId: string, subjectName: string, saved: GradeMatrixCellDto | undefined): CellView {
  const grade = saved?.grade ?? null;
  if (grade === null) {
    return { subjectId, text: 'Pend.', pending: true, adjusted: false, notPresented: false, hint: `${subjectName}: calificación pendiente` };
  }

  const notPresented = saved?.notPresented ?? false;
  const adjusted = saved?.isAdjusted ?? false;
  const hint = notPresented
    ? `${subjectName}: no presentó (7.0 automático al promover)`
    : adjusted
      ? `${subjectName}: ajustada a 7.0 (capturado ${formatGrade(saved?.capturedValue ?? null)})`
      : '';
  return { subjectId, text: formatGrade(grade), pending: false, adjusted, notPresented, hint };
}
