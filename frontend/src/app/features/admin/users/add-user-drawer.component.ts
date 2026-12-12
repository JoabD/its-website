import { Component, ElementRef, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { of } from 'rxjs';
import { catchError, map } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { CreateUserRequestDto, CreateUserResponseDto, RegionListItemDto } from '../../../api/schema';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { InputComponent } from '../../../shared/ui/input/input.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { SwipeToCloseDirective } from '../../../shared/gestures/swipe-to-close.directive';
import { ASSIGNABLE_STAFF_ROLES, ROLE_LABELS, UserRole } from '../../../domain/models';

/** Roles que se pueden dar de alta desde este panel — Student queda fuera a propósito: tiene su
 * propio flujo en Alumnos → "Agregar alumno" (matrícula, plan, cuatrimestre), que este panel no
 * replica. El backend igual lo rechaza (CreateUserCommandValidator), esto es solo para no ofrecer
 * una opción que de todos modos va a fallar.
 *
 * Teacher queda fuera también (2026-10): "Docentes" tiene su propio botón "+ Agregar profesor" con
 * su propio panel (AddTeacherDrawerComponent) — más simple (sin correo/teléfono obligatorios) y con
 * la opción de asignar como profesor a alguien que ya existe en el sistema. Este panel genérico
 * sigue siendo el alta para Administrator/Coordinador/Secretario regional, que sí necesitan correo
 * desde el inicio porque sí entran a iniciar sesión de inmediato. */
// ADR-038: only global or regional administrators for now.
const ASSIGNABLE_ROLES: readonly UserRole[] = ASSIGNABLE_STAFF_ROLES;

/**
 * Panel de Usuarios → "Agregar usuario" (RN-12: solo Administrator). Mismo patrón visual que
 * AddStudentDrawerComponent (encabezado/cuerpo/pie fijos, Esc cierra, foco vuelve a quien abrió),
 * pero de un solo paso — sin pestaña de importación masiva, que no aplica a roles de staff.
 *
 * Tras crear al usuario se muestra la contraseña temporal en el propio drawer (no en un toast, que
 * desaparece solo) para que el admin tenga tiempo de copiarla y comunicársela — el usuario nuevo
 * debe cambiarla en su primer inicio de sesión (RN-24, mustChangePassword).
 */
@Component({
  selector: 'shk-add-user-drawer',
  imports: [ButtonComponent, InputComponent, FormsModule, SwipeToCloseDirective],
  templateUrl: './add-user-drawer.component.html',
  styleUrl: './add-user-drawer.component.css',
})
export class AddUserDrawerComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly panelRef = viewChild<ElementRef<HTMLElement>>('panel');

  readonly open = input<boolean>(false);
  readonly close = output<void>();
  readonly added = output<void>();

  protected readonly assignableRoles = ASSIGNABLE_ROLES;

  protected readonly submitting = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly createdResult = signal<CreateUserResponseDto | null>(null);
  protected readonly copied = signal(false);

  protected readonly role = signal<UserRole>('Administrator');
  protected readonly fullName = signal('');
  protected readonly email = signal('');
  protected readonly phone = signal('');
  protected readonly birthDate = signal('');
  protected readonly regionId = signal('');

  protected readonly needsRegion = () => this.role() === 'RegionalCoordinator' || this.role() === 'RegionalSecretary';

  private readonly regionsResource = toSignal(
    this.api.get<RegionListItemDto[]>('/catalog/regions').pipe(catchError(() => of<RegionListItemDto[]>([]))),
    { initialValue: [] as RegionListItemDto[] },
  );
  protected readonly regions = () => this.regionsResource();

  private lastFocusedElement: HTMLElement | null = null;

  constructor() {
    effect(() => {
      const isOpen = this.open();
      if (!isOpen) {
        if (this.lastFocusedElement) {
          this.lastFocusedElement.focus();
          this.lastFocusedElement = null;
        }
        return;
      }

      this.lastFocusedElement = (document.activeElement as HTMLElement) ?? null;
      this.resetForm();
      queueMicrotask(() => this.panelRef()?.nativeElement.focus());
    });
  }

  protected roleLabel(role: UserRole): string {
    return ROLE_LABELS[role];
  }

  private resetForm(): void {
    this.role.set('Administrator');
    this.fullName.set('');
    this.email.set('');
    this.phone.set('');
    this.birthDate.set('');
    this.regionId.set('');
    this.error.set(null);
    this.createdResult.set(null);
    this.copied.set(false);
  }

  protected submit(): void {
    this.error.set(null);

    if (!this.fullName().trim() || !this.email().trim() || !this.phone().trim() || !this.birthDate()) {
      this.error.set('Completa todos los campos obligatorios.');
      return;
    }

    if (this.needsRegion() && !this.regionId()) {
      this.error.set('Selecciona una región para este rol.');
      return;
    }

    const body: CreateUserRequestDto = {
      role: this.role(),
      fullName: this.fullName().trim(),
      email: this.email().trim(),
      phone: this.phone().trim(),
      birthDate: this.birthDate(),
      regionId: this.needsRegion() ? this.regionId() : null,
    };

    this.submitting.set(true);
    this.api
      .post<CreateUserResponseDto>('/users', body)
      .pipe(
        map((response) => ({ ok: true as const, response })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.submitting.set(false);
        if (!result.ok) {
          this.error.set(result.error?.error?.detail ?? 'No se pudo agregar al usuario.');
          return;
        }
        this.createdResult.set(result.response);
        this.added.emit();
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

  protected finish(): void {
    this.close.emit();
  }
}
