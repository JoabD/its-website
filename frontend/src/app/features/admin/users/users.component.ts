import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError, map, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { AuthStore } from '../../../core/auth/auth.store';
import { PagedResultDto, ResetPasswordResponseDto, UserListItemDto } from '../../../api/schema';
import { FormsModule } from '@angular/forms';
import { IconComponent } from '../../../shared/ui/icon/icon.component';
import { TooltipDirective } from '../../../shared/ui/tooltip/tooltip.directive';
import { FilterToggleComponent } from '../../../shared/ui/filter-toggle/filter-toggle.component';
import { PaginatorComponent } from '../../../shared/ui/paginator/paginator.component';
import { createPager } from '../../../shared/ui/paginator/pager';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { ROLE_LABELS, UserRole } from '../../../domain/models';
import { AddUserDrawerComponent } from './add-user-drawer.component';
import { EditUserDrawerComponent } from './edit-user-drawer.component';

// Student queda fuera a propósito (pedido explícito del cliente, 2026-09: "bloqueame el acceso de
// los alumnos como usuarios del sistema y que no aparezcan en la tabla"). Alcance confirmado con el
// cliente: esto es solo ocultarlos de ESTE panel — su acceso real a Mis materias/Mi Kardex/Mi perfil
// no se toca aquí. Los alumnos se gestionan desde "Alumnos", que tiene su propio flujo completo.
// ADR-038: Usuarios lists administrators only (global and per region).
const ROLE_FILTER_OPTIONS: readonly UserRole[] = ['Administrator', 'RegionalCoordinator'];

/**
 * Panel de Usuarios (RN-12: alta/gestión de cuentas es exclusiva de Administrator — ruta protegida
 * con roleGuard(['Administrator'])). Reutiliza GetUsersQuery/CreateUserCommand/ResetPasswordCommand/
 * AdminUpdateUserCommand/DeleteUserCommand/SetUserStatusCommand.
 *
 * Alumnos se filtra en el cliente (línea `role !== 'Student'` en filteredUsers) en vez de tocar
 * GetUsersQuery en el backend, porque esa query la comparte la pantalla de Alumnos (filtrada por
 * Role=Student) — cambiarla ahí rompería esa otra pantalla.
 *
 * Regla de negocio explícita del cliente: el usuario en sesión no puede editarse/restablecerse su
 * propia contraseña ni inhabilitarse/eliminarse a sí mismo desde aquí — el backend ya lo rechaza en
 * cada handler, y aquí además se deshabilitan los botones en su propia fila para que la restricción
 * sea obvia antes de intentarlo, no solo un error después de hacer clic.
 */
@Component({
  selector: 'shk-users',
  imports: [ButtonComponent, FormsModule, IconComponent, TooltipDirective, PaginatorComponent, FilterToggleComponent, AddUserDrawerComponent, EditUserDrawerComponent],
  templateUrl: './users.component.html',
  styleUrl: './users.component.css',
})
export class UsersComponent {
  private readonly api = inject(ApiClient);
  private readonly auth = inject(AuthStore);
  private readonly toast = inject(ToastService);

  protected readonly roleFilterOptions = ROLE_FILTER_OPTIONS;

  protected readonly refreshTick = signal(0);
  protected readonly drawerOpen = signal(false);
  protected readonly editingUser = signal<UserListItemDto | null>(null);
  protected readonly searchText = signal('');
  protected readonly roleFilter = signal<UserRole | null>(null);
  protected readonly filtersOpen = signal(false);
  protected readonly statusFilter = signal<'Active' | 'Inactive' | null>(null);
  protected readonly resettingId = signal<string | null>(null);
  protected readonly statusUpdatingId = signal<string | null>(null);
  protected readonly deletingId = signal<string | null>(null);
  protected readonly lastResetPassword = signal<ResetPasswordResponseDto | null>(null);
  protected readonly copied = signal(false);

  private readonly users = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() =>
        this.api
          .get<PagedResultDto<UserListItemDto>>('/users', { pageSize: 500 })
          .pipe(catchError(() => of<PagedResultDto<UserListItemDto>>({ items: [], page: 1, pageSize: 500, totalItems: 0, totalPages: 0 }))),
      ),
    ),
    { initialValue: null },
  );

  protected readonly filteredUsers = computed(() => {
    const items = this.users()?.items ?? [];
    const search = this.searchText().trim().toLowerCase();
    const role = this.roleFilter();
    const status = this.statusFilter();

    return items.filter((user) => {
      if (user.role === 'Student') return false;
      const matchesSearch =
        !search || user.fullName.toLowerCase().includes(search) || String(user.enrollmentNumber).includes(search) || (user.matricula ?? '').toLowerCase().includes(search);
      const matchesRole = !role || user.role === role;
      const matchesStatus = !status || (status === 'Active' ? user.status === 'Active' : user.status !== 'Active');
      return matchesSearch && matchesRole && matchesStatus;
    }).sort((a, b) => a.fullName.localeCompare(b.fullName, 'es'));
  });

  /** ADR-034: 10 por página; vuelve a la 1 al cambiar búsqueda o filtros. */
  protected readonly pager = createPager(() => this.filteredUsers(), () => [this.searchText(), this.roleFilter(), this.statusFilter()]);

  protected statusLabel(status: string): string {
    return status === 'Active' ? 'Activo' : status === 'Blocked' ? 'Bloqueado' : 'Inhabilitado';
  }

  protected statusTone(status: string): string {
    return status === 'Active' ? 'is-success' : status === 'Blocked' ? 'is-danger' : 'is-muted';
  }

  protected roleLabel(role: UserRole): string {
    return ROLE_LABELS[role];
  }

  protected isSelf(user: UserListItemDto): boolean {
    return user.id === this.auth.user()?.id;
  }

  protected resetPassword(user: UserListItemDto): void {
    if (this.isSelf(user) || this.resettingId() !== null) return;

    if (!confirm(`¿Restablecer la contraseña de ${user.fullName}? Se generará una nueva contraseña temporal y se le notificará por correo.`)) {
      return;
    }

    this.resettingId.set(user.id);
    this.api
      .post<ResetPasswordResponseDto>(`/users/${user.id}/reset-password`, {})
      .pipe(
        map((response) => ({ ok: true as const, response })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.resettingId.set(null);
        if (!result.ok) {
          this.toast.error(result.error?.error?.detail ?? 'No se pudo restablecer la contraseña.');
          return;
        }
        this.lastResetPassword.set(result.response);
      });
  }

  protected toggleStatus(user: UserListItemDto): void {
    if (this.isSelf(user) || this.statusUpdatingId() !== null) return;

    const activating = user.status !== 'Active';
    const verb = activating ? 'activar' : 'inhabilitar';
    if (!confirm(`¿Seguro que deseas ${verb} a ${user.fullName}?`)) return;

    this.statusUpdatingId.set(user.id);
    this.api
      .post<void>(`/users/${user.id}/status`, { active: activating })
      .pipe(
        map(() => ({ ok: true as const })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.statusUpdatingId.set(null);
        if (!result.ok) {
          this.toast.error(result.error?.error?.detail ?? 'No se pudo actualizar el estatus del usuario.');
          return;
        }
        this.toast.success(activating ? 'Usuario activado.' : 'Usuario inhabilitado.');
        this.refreshTick.update((n) => n + 1);
      });
  }

  protected deleteUser(user: UserListItemDto): void {
    if (this.isSelf(user) || this.deletingId() !== null) return;

    if (!confirm(`¿Eliminar permanentemente a ${user.fullName}? Esta acción no se puede deshacer.`)) return;

    this.deletingId.set(user.id);
    this.api
      .delete<void>(`/users/${user.id}`)
      .pipe(
        map(() => ({ ok: true as const })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.deletingId.set(null);
        if (!result.ok) {
          this.toast.error(result.error?.error?.detail ?? 'No se pudo eliminar al usuario.');
          return;
        }
        this.toast.success('Usuario eliminado.');
        this.refreshTick.update((n) => n + 1);
      });
  }

  protected copyPassword(password: string): void {
    navigator.clipboard
      ?.writeText(password)
      .then(() => {
        this.copied.set(true);
        setTimeout(() => this.copied.set(false), 2000);
      })
      .catch(() => this.toast.error('No se pudo copiar automáticamente — selecciónala manualmente.'));
  }
}
