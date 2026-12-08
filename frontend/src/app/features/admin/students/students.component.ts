import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { RouterLink } from '@angular/router';
import { of } from 'rxjs';
import { catchError, map, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { KardexResponseDto, PagedResultDto, UserListItemDto } from '../../../api/schema';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { BadgeComponent } from '../../../shared/ui/badge/badge.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { MODALITY_LABELS, STUDY_PLAN_LABELS } from '../../../domain/models';
import { AddStudentDrawerComponent } from './add-student-drawer.component';
import { AcademicDocumentsComponent } from '../kardex/academic-documents.component';

/**
 * Plan de control escolar, fase 5: "Alumnos" separado de la antigua página genérica "Usuarios"
 * (que mezclaba todos los roles). Reutiliza GetUsersQuery filtrado por Role=Student — el backend
 * ya acota automáticamente por región cuando quien consulta es RegionalCoordinator/
 * RegionalSecretary (RN-09, ver GetUsersQueryHandler), así que aquí no hace falta repetir ese
 * chequeo: si esta pantalla devuelve datos, ya vienen correctamente acotados.
 *
 * Nota: la llamada anterior (en el viejo "Usuarios") tipaba la respuesta como arreglo plano
 * (`UserListItemDto[]`) cuando el backend siempre devolvió `PagedResult<UserListItem>` — un bug
 * que hacía que la tabla nunca pintara filas. Se corrige aquí leyendo `.items`.
 *
 * "Dar de baja"/"Reactivar" y "Eliminar" (pedido explícito del cliente, 2026-09): mismo patrón de
 * UI/UX que el panel de Usuarios (confirm() + toast + botón deshabilitado mientras se guarda), pero
 * "Eliminar" además solo se habilita cuando el alumno ya está Inactivo — el backend
 * (DeleteStudentCommandHandler) lo exige igual, este candado en el botón es solo para que la
 * restricción sea obvia antes de intentarlo, no solo un error después de hacer clic.
 */
@Component({
  selector: 'shk-students',
  imports: [CardComponent, BadgeComponent, ButtonComponent, AddStudentDrawerComponent, RouterLink, AcademicDocumentsComponent],
  templateUrl: './students.component.html',
  styleUrl: './students.component.css',
})
export class StudentsComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  protected readonly refreshTick = signal(0);
  protected readonly drawerOpen = signal(false);

  /** Fila con el panel "Documentos" abierto (ADR-021): boleta por término congelado, Kardex oficial o constancia. */
  protected readonly documentsStudentId = signal<string | null>(null);
  protected readonly documentsKardex = toSignal(
    toObservable(this.documentsStudentId).pipe(
      switchMap((id) => (id ? this.api.get<KardexResponseDto>(`/kardex/${id}`).pipe(catchError(() => of(null))) : of(null))),
    ),
    { initialValue: null as KardexResponseDto | null },
  );

  protected toggleDocuments(studentId: string): void {
    this.documentsStudentId.update((current) => (current === studentId ? null : studentId));
  }

  protected readonly searchText = signal('');
  protected readonly modalityFilter = signal<string | null>(null);
  protected readonly statusFilter = signal<string | null>(null);
  protected readonly statusUpdatingId = signal<string | null>(null);
  protected readonly deletingId = signal<string | null>(null);

  private readonly students = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() =>
        this.api
          .get<PagedResultDto<UserListItemDto>>('/users', { role: 'Student', pageSize: 500 })
          .pipe(catchError(() => of<PagedResultDto<UserListItemDto>>({ items: [], page: 1, pageSize: 500, totalItems: 0, totalPages: 0 }))),
      ),
    ),
    { initialValue: null },
  );

  protected readonly filteredStudents = computed(() => {
    const items = this.students()?.items ?? [];
    const search = this.searchText().trim().toLowerCase();
    const modality = this.modalityFilter();
    const status = this.statusFilter();

    return items.filter((student) => {
      const matchesSearch =
        !search || student.fullName.toLowerCase().includes(search) || String(student.enrollmentNumber).includes(search);
      const matchesModality = !modality || student.modality === modality;
      const matchesStatus = !status || student.status === status;
      return matchesSearch && matchesModality && matchesStatus;
    });
  });

  protected modalityLabel(modality: string): string {
    return MODALITY_LABELS[modality as keyof typeof MODALITY_LABELS] ?? modality;
  }

  protected planLabel(plan: string): string {
    return STUDY_PLAN_LABELS[plan as keyof typeof STUDY_PLAN_LABELS] ?? plan;
  }

  protected statusLabel(status: string): string {
    return { Active: 'Activo', Blocked: 'Bloqueado', Inactive: 'Inactivo' }[status] ?? status;
  }

  protected toggleStatus(student: UserListItemDto): void {
    if (this.statusUpdatingId() !== null) return;

    const activating = student.status === 'Inactive';
    const verb = activating ? 'reactivar' : 'dar de baja a';
    if (!confirm(`¿Seguro que deseas ${verb} ${student.fullName}?`)) return;

    this.statusUpdatingId.set(student.id);
    this.api
      .post<void>(`/students/${student.id}/status`, { active: activating })
      .pipe(
        map(() => ({ ok: true as const })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.statusUpdatingId.set(null);
        if (!result.ok) {
          this.toast.error(result.error?.error?.detail ?? 'No se pudo actualizar el estatus del alumno.');
          return;
        }
        this.toast.success(activating ? 'Alumno reactivado.' : 'Alumno dado de baja.');
        this.refreshTick.update((n) => n + 1);
      });
  }

  protected deleteStudent(student: UserListItemDto): void {
    if (student.status !== 'Inactive' || this.deletingId() !== null) return;

    if (!confirm(`¿Eliminar permanentemente a ${student.fullName}? Esta acción no se puede deshacer.`)) return;

    this.deletingId.set(student.id);
    this.api
      .delete<void>(`/students/${student.id}`)
      .pipe(
        map(() => ({ ok: true as const })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.deletingId.set(null);
        if (!result.ok) {
          this.toast.error(result.error?.error?.detail ?? 'No se pudo eliminar al alumno.');
          return;
        }
        this.toast.success('Alumno eliminado.');
        this.refreshTick.update((n) => n + 1);
      });
  }
}
