import { Component, computed, inject, signal } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { ActivatedRoute } from '@angular/router';
import { of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { PagedResultDto, UserListItemDto } from '../../../api/schema';
import { AuthStore } from '../../../core/auth/auth.store';
import { FormsModule } from '@angular/forms';
import { PaginatorComponent } from '../../../shared/ui/paginator/paginator.component';
import { createPager } from '../../../shared/ui/paginator/pager';
import { StudentRowView, toStudentRowView } from '../students/students-view';
import { KardexViewComponent } from './kardex-view.component';

/**
 * Plan de control escolar, fase 8: Kardex desde el panel admin. Administrator/RegionalCoordinator/
 * RegionalSecretary buscan un alumno (mismo endpoint /users?role=Student que ya usa "Alumnos" —
 * el backend acota por región para Coordinador/Secretario, RN-09) y ven su Kardex embebido.
 *
 * Rediseño del flujo de asignación (2026-10): esta pantalla ES el "detalle del alumno" donde se
 * asignan/corrigen calificaciones por cuatrimestre/semestre que pidió el cliente — antes solo
 * tenía su propio buscador, sin relación con "Alumnos"; ahora también se puede llegar aquí
 * directamente desde el botón "Calificaciones" de cada fila en Alumnos (?studentId=...), y para
 * Administrator el Kardex se abre en modo editable (ADR-021: solo correcciones con motivo sobre
 * boletas congeladas; la captura normal vive en Calificaciones).
 */
@Component({
  selector: 'shk-kardex-admin',
  imports: [FormsModule, PaginatorComponent, KardexViewComponent],
  templateUrl: './kardex-admin.component.html',
  styleUrl: './kardex-admin.component.css',
})
export class KardexAdminComponent {
  private readonly api = inject(ApiClient);
  private readonly auth = inject(AuthStore);
  private readonly route = inject(ActivatedRoute);

  protected readonly searchText = signal('');
  protected readonly selectedStudentId = signal<string | null>(null);
  protected readonly isAdmin = () => this.auth.role() === 'Administrator';

  private static readonly EMPTY_RESULT: PagedResultDto<UserListItemDto> = { items: [], page: 1, pageSize: 500, totalItems: 0, totalPages: 0 };

  private readonly allStudents = toSignal(
    this.api.get<PagedResultDto<UserListItemDto>>('/users', { role: 'Student', pageSize: 500 }).pipe(
      catchError(() => of(KardexAdminComponent.EMPTY_RESULT)),
    ),
    { initialValue: KardexAdminComponent.EMPTY_RESULT },
  );

  constructor() {
    // Llegada directa desde "Alumnos" → botón "Calificaciones" de una fila (?studentId=...): abre
    // el Kardex de ese alumno de inmediato, sin obligar a volver a buscarlo por nombre.
    this.route.queryParamMap.subscribe((params) => {
      const studentId = params.get('studentId');
      if (studentId) this.selectedStudentId.set(studentId);
    });
  }

  protected onSearchInput(value: string): void {
    this.searchText.set(value);
  }

  /** ADR-034: lista completa (10 por página) filtrada por nombre, matrícula o correo. */
  protected readonly students = computed<StudentRowView[]>(() => {
    const text = this.searchText().trim().toLowerCase();
    return this.allStudents()
      .items.filter(
        (s) =>
          !text ||
          s.fullName.toLowerCase().includes(text) ||
          (s.matricula ?? '').toLowerCase().includes(text) ||
          String(s.enrollmentNumber).includes(text) ||
          (s.email ?? '').toLowerCase().includes(text),
      )
      .sort((a, b) => a.fullName.localeCompare(b.fullName, 'es'))
      .map(toStudentRowView);
  });

  protected readonly pager = createPager(() => this.students(), () => this.searchText());

  protected readonly selectedStudent = computed(() => {
    const id = this.selectedStudentId();
    return id ? (this.allStudents().items.find((s) => s.id === id) ?? null) : null;
  });
}
