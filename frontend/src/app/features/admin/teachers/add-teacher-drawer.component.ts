import { Component, ElementRef, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { of } from 'rxjs';
import { catchError, debounceTime, distinctUntilChanged, map, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import {
  AssignTeacherRoleRequestDto,
  CreateUserRequestDto,
  CreateUserResponseDto,
  PagedResultDto,
  RegionListItemDto,
  UserListItemDto,
} from '../../../api/schema';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { BadgeComponent } from '../../../shared/ui/badge/badge.component';
import { InputComponent } from '../../../shared/ui/input/input.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { SwipeToCloseDirective } from '../../../shared/gestures/swipe-to-close.directive';
import { ROLE_LABELS } from '../../../domain/models';

type Mode = 'new' | 'existing';

/** ¿Esta persona ya puede dar clases, por rol principal o adicional? Ver User.CanTeach (backend). */
function canTeach(user: UserListItemDto): boolean {
  return user.role === 'Teacher' || user.extraRoles.includes('Teacher');
}

/**
 * "Docentes" → "+ Agregar profesor" (2026-10, tercera vuelta tras probar las dos versiones
 * anteriores): dos ajustes más, pedidos directamente por la usuaria.
 *
 * 1) La fecha de nacimiento dejó de ser obligatoria — de hecho se quitó por completo de este
 *    formulario — y se reemplazó por "¿en qué región(es) da clases?" ("un profesor puede ser
 *    asignado a varias regiones y tener múltiples materias"). Es un selector de varias casillas, no
 *    un <select> de una sola región, a propósito: un profesor puede dar clases en más de una región
 *    desde el primer día.
 *
 * 2) El modo "Ya tiene cuenta" YA NO reemplaza el rol de la persona. Antes, si alguien ya era por
 *    ejemplo Coordinador regional, asignarlo como profesor le quitaba ese rol — "no necesitamos
 *    revocar ni un rol, si es Admin así que se quede, puede mantener el rol admin y el de maestro,
 *    un usuario puede tener múltiples roles". Ahora este modo llama a un endpoint nuevo
 *    (POST /users/{id}/teacher-role, ver AssignTeacherRoleCommand) que AGREGA Teacher como rol
 *    adicional sin tocar el rol principal — y el texto en pantalla lo deja así de claro, en vez de
 *    advertir que "va a perder su rol".
 *
 * Es un componente propio (no una variante de AddUserDrawerComponent) a propósito: el selector
 * "nuevo/existente" y el multi-selector de regiones solo tienen sentido aquí, y así el panel
 * genérico de "Usuarios" (que sí necesita correo desde el inicio, para Administrador/Coordinación/
 * Secretaría, y no maneja regiones de enseñanza) no se complica con un caso que no le aplica.
 */
@Component({
  selector: 'shk-add-teacher-drawer',
  imports: [ButtonComponent, BadgeComponent, InputComponent, FormsModule, SwipeToCloseDirective],
  templateUrl: './add-teacher-drawer.component.html',
  styleUrl: './add-teacher-drawer.component.css',
})
export class AddTeacherDrawerComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly panelRef = viewChild<ElementRef<HTMLElement>>('panel');

  readonly open = input<boolean>(false);
  readonly close = output<void>();
  readonly added = output<void>();

  protected readonly mode = signal<Mode>('new');

  // --- Catálogo de regiones (ver AddUserDrawerComponent, mismo endpoint) ---
  private readonly regionsResource = toSignal(
    this.api.get<RegionListItemDto[]>('/catalog/regions').pipe(catchError(() => of<RegionListItemDto[]>([]))),
    { initialValue: [] as RegionListItemDto[] },
  );
  protected readonly regions = () => this.regionsResource();

  // --- Modo "nuevo" ---
  protected readonly submitting = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly createdResult = signal<CreateUserResponseDto | null>(null);
  protected readonly lastEmailProvided = signal(false);
  protected readonly copied = signal(false);

  protected readonly fullName = signal('');
  protected readonly email = signal('');
  protected readonly phone = signal('');

  // Compartido entre ambos modos (2026-10, "un profesor puede ser asignado a varias regiones"):
  // regiones donde la persona va a dar clases. Se vacía cada vez que cambia el modo o la persona
  // seleccionada, para no arrastrar regiones elegidas para alguien más.
  protected readonly teachingRegionIds = signal<string[]>([]);

  // --- Modo "ya tiene cuenta" ---
  protected readonly searchText = signal('');
  protected readonly selectedUser = signal<UserListItemDto | null>(null);
  protected readonly assignedUser = signal<UserListItemDto | null>(null);

  private readonly searchResultsSignal = toSignal(
    toObservable(this.searchText).pipe(
      debounceTime(300),
      distinctUntilChanged(),
      switchMap((term) => {
        const trimmed = term.trim();
        if (trimmed.length < 2) return of<UserListItemDto[] | null>(null);
        return this.api
          .get<PagedResultDto<UserListItemDto>>('/users', { search: trimmed, pageSize: 10 })
          .pipe(
            // Ya no filtra solo por role !== 'Teacher': alguien con Teacher como rol ADICIONAL
            // (ver canTeach()) ya no tiene nada que ganar aquí — pero alguien cuyo rol principal YA
            // es Teacher y que no ha sido excluido antes sí debía quedar fuera igual.
            map((response) => response.items.filter((u) => !canTeach(u))),
            catchError(() => of<UserListItemDto[]>([])),
          );
      }),
    ),
    { initialValue: null },
  );
  protected readonly searchResults = () => this.searchResultsSignal();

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

  protected roleLabel(role: UserListItemDto['role']): string {
    return ROLE_LABELS[role];
  }

  protected setMode(mode: Mode): void {
    this.mode.set(mode);
    this.error.set(null);
    this.teachingRegionIds.set([]);
  }

  protected toggleRegion(regionId: string): void {
    const current = this.teachingRegionIds();
    this.teachingRegionIds.set(current.includes(regionId) ? current.filter((id) => id !== regionId) : [...current, regionId]);
  }

  private resetForm(): void {
    this.mode.set('new');
    this.fullName.set('');
    this.email.set('');
    this.phone.set('');
    this.teachingRegionIds.set([]);
    this.error.set(null);
    this.createdResult.set(null);
    this.copied.set(false);
    this.searchText.set('');
    this.selectedUser.set(null);
    this.assignedUser.set(null);
  }

  protected submitNew(): void {
    this.error.set(null);

    if (!this.fullName().trim()) {
      this.error.set('Completa el nombre.');
      return;
    }

    if (this.teachingRegionIds().length === 0) {
      this.error.set('Elige al menos una región donde dará clases.');
      return;
    }

    const email = this.email().trim();
    const phone = this.phone().trim();

    const body: CreateUserRequestDto = {
      role: 'Teacher',
      fullName: this.fullName().trim(),
      email: email || null,
      phone: phone || null,
      regionIds: this.teachingRegionIds(),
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
          this.error.set(result.error?.error?.detail ?? 'No se pudo agregar al profesor.');
          return;
        }
        this.lastEmailProvided.set(!!email);
        this.createdResult.set(result.response);
        this.added.emit();
      });
  }

  protected submitExisting(): void {
    const user = this.selectedUser();
    if (!user) return;

    this.error.set(null);

    if (this.teachingRegionIds().length === 0) {
      this.error.set('Elige al menos una región donde dará clases.');
      return;
    }

    // Ver AssignTeacherRoleCommand (backend): a diferencia de la versión anterior, esto YA NO llama
    // a PUT /users/{id} (que reemplazaría el rol principal) — agrega Teacher como rol adicional.
    const body: AssignTeacherRoleRequestDto = { regionIds: this.teachingRegionIds() };

    this.submitting.set(true);
    this.api
      .post<void>(`/users/${user.id}/teacher-role`, body)
      .pipe(
        map(() => ({ ok: true as const })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.submitting.set(false);
        if (!result.ok) {
          this.error.set(result.error?.error?.detail ?? 'No se pudo agregar el rol de profesor.');
          return;
        }
        this.assignedUser.set(user);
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
