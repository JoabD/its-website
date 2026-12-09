import { Component, ElementRef, computed, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { of } from 'rxjs';
import { catchError, map } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { AdminUpdateUserRequestDto, UserListItemDto } from '../../../api/schema';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { InputComponent } from '../../../shared/ui/input/input.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { SwipeToCloseDirective } from '../../../shared/gestures/swipe-to-close.directive';

/**
 * Panel de Usuarios → editar (side panel, mismo patrón visual que AddUserDrawerComponent/
 * AddStudentDrawerComponent). A diferencia de "Agregar usuario", aquí la contraseña es OPCIONAL y,
 * cuando se captura, es la que el admin escribe — no una temporal aleatoria (pedido explícito del
 * cliente: "debe ser un password que pueda agregarse"). Dejar el campo vacío conserva la contraseña
 * vigente del usuario.
 *
 * Al guardar, el backend (AdminUpdateUserCommandHandler) siempre notifica por correo al usuario con
 * su información actualizada, incluyendo la contraseña en texto plano solo si de verdad se cambió.
 *
 * ADR-032: para ALUMNOS (se abre desde Calificaciones → «Editar alumno») no hay sección de
 * contraseña ni correo de aviso — los alumnos no tienen acceso al sistema por ahora.
 */
@Component({
  selector: 'shk-edit-user-drawer',
  imports: [ButtonComponent, InputComponent, FormsModule, SwipeToCloseDirective],
  templateUrl: './edit-user-drawer.component.html',
  styleUrl: './edit-user-drawer.component.css',
})
export class EditUserDrawerComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly panelRef = viewChild<ElementRef<HTMLElement>>('panel');

  readonly open = input<boolean>(false);
  readonly user = input<UserListItemDto | null>(null);
  readonly close = output<void>();
  readonly updated = output<void>();

  protected readonly submitting = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly fullName = signal('');
  protected readonly email = signal('');
  protected readonly phone = signal('');
  protected readonly newPassword = signal('');
  /** ADR-032: los alumnos no tienen usuario por ahora, así que no se les asigna contraseña. */
  protected readonly isStudent = computed(() => this.user()?.role === 'Student');

  private lastFocusedElement: HTMLElement | null = null;

  constructor() {
    effect(() => {
      const isOpen = this.open();
      const u = this.user();
      if (!isOpen) {
        if (this.lastFocusedElement) {
          this.lastFocusedElement.focus();
          this.lastFocusedElement = null;
        }
        return;
      }

      this.lastFocusedElement = (document.activeElement as HTMLElement) ?? null;
      this.fullName.set(u?.fullName ?? '');
      this.email.set(u?.email ?? '');
      this.phone.set(u?.phone ?? '');
      this.newPassword.set('');
      this.error.set(null);
      queueMicrotask(() => this.panelRef()?.nativeElement.focus());
    });
  }

  protected submit(): void {
    const u = this.user();
    if (!u) return;

    this.error.set(null);

    if (!this.fullName().trim() || !this.email().trim() || !this.phone().trim()) {
      this.error.set('Completa todos los campos obligatorios.');
      return;
    }

    const password = this.isStudent() ? '' : this.newPassword().trim();
    if (password && password.length < 8) {
      this.error.set('La nueva contraseña debe tener al menos 8 caracteres.');
      return;
    }

    const body: AdminUpdateUserRequestDto = {
      fullName: this.fullName().trim(),
      email: this.email().trim(),
      phone: this.phone().trim(),
      newPassword: password || null,
    };

    this.submitting.set(true);
    this.api
      .put<void>(`/users/${u.id}/profile`, body)
      .pipe(
        map(() => ({ ok: true as const })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.submitting.set(false);
        if (!result.ok) {
          this.error.set(result.error?.error?.detail ?? 'No se pudo guardar el usuario.');
          return;
        }
        this.toast.success(this.isStudent() ? 'Alumno actualizado.' : 'Usuario actualizado — se le notificó por correo.');
        this.updated.emit();
        this.close.emit();
      });
  }
}
