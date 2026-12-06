import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { PagedResultDto, UserListItemDto } from '../../../api/schema';
import { ROLE_LABELS } from '../../../domain/models';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { BadgeComponent } from '../../../shared/ui/badge/badge.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { AddTeacherDrawerComponent } from './add-teacher-drawer.component';

/**
 * Plan de control escolar, fase 5: "Docentes" separado de la antigua página genérica "Usuarios".
 * Reutiliza GetUsersQuery filtrado por Role=Teacher. A diferencia de Alumnos, esta pantalla queda
 * restringida a Administrator (roleGuard de la ruta): en el modelo de dominio actual un Teacher no
 * tiene región asignada (User.Region es null para ese rol — solo Student/RegionalCoordinator/
 * RegionalSecretary la requieren), así que el alcance regional de un coordinador no tiene nada que
 * filtrar aquí; abrir esta vista a coordinadores no les mostraría nada útil.
 *
 * "¿En dónde agregas profesores?" (2026-10, comentario directo de la usuaria probando el sistema):
 * esta pantalla nunca tuvo un botón para dar de alta a un profesor. Se agrega "+ Agregar profesor",
 * que abre AddTeacherDrawerComponent — un panel propio (no el genérico de "Usuarios") con dos modos:
 * dar de alta a alguien nuevo (sin pedir correo/teléfono, que por ahora no hacen falta) o asignar el
 * rol de Profesor a alguien que ya existe en el sistema con otro rol, buscándolo por nombre o correo.
 *
 * 2026-10 ("un usuario puede tener múltiples roles" / "varias regiones"): GetUsersQuery con
 * role=Teacher ya trae también a quien tiene Teacher como rol ADICIONAL (ver User.ExtraRoles) —
 * por eso esta lista ahora puede incluir, por ejemplo, a un Administrador que también da clases. La
 * columna "Rol" deja claro cuál es su rol principal (y, si aplica, que Profesor es adicional), y
 * "Regiones" muestra dónde da clases (User.TeachingRegions) — antes no había ninguna de las dos
 * porque un Teacher nunca tenía región propia en este sistema.
 */
@Component({
  selector: 'shk-teachers',
  imports: [CardComponent, BadgeComponent, ButtonComponent, AddTeacherDrawerComponent],
  templateUrl: './teachers.component.html',
  styleUrl: './teachers.component.css',
})
export class TeachersComponent {
  private readonly api = inject(ApiClient);
  protected readonly refreshTick = signal(0);
  protected readonly drawerOpen = signal(false);

  protected readonly searchText = signal('');

  private readonly teachers = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() =>
        this.api
          .get<PagedResultDto<UserListItemDto>>('/users', { role: 'Teacher', pageSize: 500 })
          .pipe(catchError(() => of<PagedResultDto<UserListItemDto>>({ items: [], page: 1, pageSize: 500, totalItems: 0, totalPages: 0 }))),
      ),
    ),
    { initialValue: null },
  );

  protected readonly filteredTeachers = computed(() => {
    const items = this.teachers()?.items ?? [];
    const search = this.searchText().trim().toLowerCase();
    if (!search) return items;
    return items.filter((teacher) => teacher.fullName.toLowerCase().includes(search) || String(teacher.enrollmentNumber).includes(search));
  });

  protected statusLabel(status: string): string {
    return { Active: 'Activo', Blocked: 'Bloqueado', Inactive: 'Inactivo' }[status] ?? status;
  }

  protected roleLabel(role: UserListItemDto['role']): string {
    return ROLE_LABELS[role];
  }
}
