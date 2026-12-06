import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { of } from 'rxjs';
import { catchError, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { AuthStore } from '../../../core/auth/auth.store';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';

/** RN-23: el alumno puede actualizar datos de contacto propios; matrícula/rol/estatus son de solo lectura aquí. */
@Component({
  selector: 'shk-my-profile',
  imports: [ReactiveFormsModule, CardComponent, ButtonComponent],
  templateUrl: './my-profile.component.html',
  styleUrl: './my-profile.component.css',
})
export class MyProfileComponent {
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  protected readonly auth = inject(AuthStore);

  protected readonly saving = signal(false);

  protected readonly form = this.fb.group({
    email: this.fb.control(this.auth.user()?.email ?? '', [Validators.required, Validators.email]),
    phone: this.fb.control('', Validators.required),
  });

  protected submit(): void {
    if (this.form.invalid) return;
    this.saving.set(true);

    this.api.put('/students/me/profile', this.form.getRawValue()).pipe(
      tap({
        next: () => this.toast.success('Información actualizada.'),
        error: () => this.toast.error('No se pudo actualizar la información.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.saving.set(false));
  }
}
