import { Component, ElementRef, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError, finalize, map } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { CalendarEventDto, RegionListItemDto } from '../../../api/schema';
import { AuthStore } from '../../../core/auth/auth.store';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { BadgeComponent } from '../../../shared/ui/badge/badge.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { SwipeToCloseDirective } from '../../../shared/gestures/swipe-to-close.directive';

type DrawerMode = 'create' | 'view';

/**
 * Calendario institucional (panel admin visual, angular-calendar) → drawer para publicar un
 * evento nuevo (click en un día vacío o botón "Agregar evento") o ver/eliminar uno existente
 * (click en un evento). Estructura calcada de los otros drawers del panel (encabezado/cuerpo/pie
 * fijos, Esc cierra, foco regresa a quien abrió el drawer) para consistencia visual.
 *
 * Reutiliza ReactiveFormsModule + FormGroup (no ngModel suelto) a propósito: ya hubo un bug real
 * en el drawer de alumnos por usar [ngModel] sin FormGroup dentro de un <form> (NG01352) — con
 * FormGroup ese problema no existe.
 */
@Component({
  selector: 'shk-calendar-event-drawer',
  imports: [ButtonComponent, BadgeComponent, ReactiveFormsModule, DatePipe, SwipeToCloseDirective],
  templateUrl: './calendar-event-drawer.component.html',
  styleUrl: './calendar-event-drawer.component.css',
})
export class CalendarEventDrawerComponent {
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  protected readonly auth = inject(AuthStore);
  private readonly panelRef = viewChild<ElementRef<HTMLElement>>('panel');

  readonly open = input<boolean>(false);
  readonly mode = input<DrawerMode>('create');
  readonly viewEvent = input<CalendarEventDto | null>(null);
  readonly defaultDate = input<Date | null>(null);
  readonly close = output<void>();
  readonly saved = output<void>();
  readonly deleted = output<void>();

  protected readonly saving = signal(false);
  protected readonly deleting = signal(false);
  protected readonly formError = signal<string | null>(null);
  protected readonly deleteError = signal<string | null>(null);

  protected readonly regions = toSignal(
    this.api.get<RegionListItemDto[]>('/catalog/regions').pipe(catchError(() => of<RegionListItemDto[]>([]))),
    { initialValue: [] as RegionListItemDto[] },
  );

  protected readonly form = this.fb.group({
    title: this.fb.control('', [Validators.required, Validators.maxLength(160)]),
    description: this.fb.control(''),
    startAt: this.fb.control('', Validators.required),
    endAt: this.fb.control(''),
    regionId: this.fb.control<string | null>(null),
  });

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
      this.formError.set(null);
      this.deleteError.set(null);

      if (this.mode() === 'create') {
        const base = this.defaultDate() ?? new Date();
        const prefilled = new Date(base);
        if (!this.defaultDate()) {
          // Botón "Agregar evento" sin día preseleccionado: sugiere la próxima hora en punto.
          prefilled.setMinutes(0, 0, 0);
          prefilled.setHours(prefilled.getHours() + 1);
        } else {
          prefilled.setHours(9, 0, 0, 0);
        }
        this.form.reset({ title: '', description: '', startAt: toDatetimeLocal(prefilled), endAt: '', regionId: null });
      }

      queueMicrotask(() => this.panelRef()?.nativeElement.focus());
    });
  }

  protected submit(): void {
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      this.formError.set('Completa el título y la fecha de inicio.');
      return;
    }

    this.formError.set(null);
    this.saving.set(true);

    const raw = this.form.getRawValue();
    const payload = {
      title: raw.title,
      description: raw.description || null,
      startAtUtc: new Date(raw.startAt).toISOString(),
      endAtUtc: raw.endAt ? new Date(raw.endAt).toISOString() : null,
      regionId: this.auth.role() === 'Administrator' ? raw.regionId : null,
    };

    this.api
      .post('/calendar', payload)
      .pipe(
        catchError((error) => {
          this.formError.set(error?.error?.detail ?? 'No se pudo publicar el evento.');
          return of(null);
        }),
        finalize(() => this.saving.set(false)),
      )
      .subscribe((result) => {
        if (result === null) return;
        this.toast.success('Evento publicado en el calendario.');
        this.saved.emit();
        this.close.emit();
      });
  }

  protected deleteEvent(): void {
    const e = this.viewEvent();
    if (!e) return;

    this.deleteError.set(null);
    this.deleting.set(true);

    this.api
      .delete(`/calendar/${e.id}`)
      .pipe(
        map(() => ({ ok: true as const })),
        catchError((error) => of({ ok: false as const, error })),
        finalize(() => this.deleting.set(false)),
      )
      .subscribe((result) => {
        if (!result.ok) {
          this.deleteError.set(result.error?.error?.detail ?? 'No se pudo eliminar el evento.');
          return;
        }
        this.toast.success('Evento eliminado.');
        this.deleted.emit();
        this.close.emit();
      });
  }
}

function toDatetimeLocal(date: Date): string {
  const pad = (n: number) => n.toString().padStart(2, '0');
  return `${date.getFullYear()}-${pad(date.getMonth() + 1)}-${pad(date.getDate())}T${pad(date.getHours())}:${pad(date.getMinutes())}`;
}
