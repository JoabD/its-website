import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { AnnouncementListItemDto } from '../../../api/schema';
import { AuthStore } from '../../../core/auth/auth.store';
import { PaginatorComponent } from '../../../shared/ui/paginator/paginator.component';
import { createPager } from '../../../shared/ui/paginator/pager';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';

/**
 * Plan de control escolar, fase 6: avisos institucionales. Publicarlos es EXCLUSIVO de cuentas
 * maestras (Administrator) — el formulario de creación solo se muestra a ese rol; el backend
 * revalida con [RequireRole(Administrator)] (nunca confiar solo en ocultar el botón). Cualquier
 * persona autenticada puede leerlos.
 */
@Component({
  selector: 'shk-announcements',
  imports: [ButtonComponent, PaginatorComponent, ReactiveFormsModule, DatePipe],
  templateUrl: './announcements.component.html',
  styleUrl: './announcements.component.css',
})
export class AnnouncementsComponent {
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  protected readonly auth = inject(AuthStore);

  protected readonly publishing = signal(false);
  private readonly refreshTick = signal(0);

  protected readonly form = this.fb.group({
    title: this.fb.control('', [Validators.required, Validators.maxLength(160)]),
    body: this.fb.control('', Validators.required),
  });

  protected readonly announcements = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() =>
        this.api
          .get<AnnouncementListItemDto[]>('/announcements', { limit: 30 })
          .pipe(catchError(() => of<AnnouncementListItemDto[]>([]))),
      ),
    ),
    { initialValue: [] as AnnouncementListItemDto[] },
  );

  /** ADR-034: 10 por página. */
  protected readonly pager = createPager(() => this.announcements(), () => null);

  protected submit(): void {
    if (this.form.invalid) return;
    this.publishing.set(true);

    this.api.post('/announcements', this.form.getRawValue()).pipe(
      tap({
        next: () => {
          this.toast.success('Aviso publicado y enviado a los docentes.');
          this.form.reset({ title: '', body: '' });
          this.refreshTick.update((n) => n + 1);
        },
        error: () => this.toast.error('No se pudo publicar el aviso.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.publishing.set(false));
  }
}
