import { Component, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Router } from '@angular/router';
import { of } from 'rxjs';
import { catchError, tap } from 'rxjs/operators';
import { ChangePasswordResponseDto } from '../../../api/schema';
import { ApiClient } from '../../../core/http/api-client';
import { AuthStore } from '../../../core/auth/auth.store';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';

/**
 * RN-24: cambio de contraseña obligatorio (temporal o migrada de PHP). Ningún otro endpoint
 * responde hasta completar este paso (ver mustChangePasswordGuard); el backend es quien decide
 * cuándo mustChangePassword pasa a false — esta pantalla solo refresca /auth/me tras el éxito.
 */
@Component({
  selector: 'shk-change-password',
  imports: [ReactiveFormsModule, ButtonComponent],
  templateUrl: './change-password.component.html',
  styleUrl: './change-password.component.css',
})
export class ChangePasswordComponent {
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly api = inject(ApiClient);
  private readonly auth = inject(AuthStore);
  private readonly router = inject(Router);
  private readonly toast = inject(ToastService);

  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly form = this.fb.group({
    currentPassword: this.fb.control('', Validators.required),
    newPassword: this.fb.control('', [Validators.required, Validators.minLength(8)]),
  });

  protected submit(): void {
    if (this.form.invalid) return;
    this.saving.set(true);
    this.error.set(null);

    // ADR-040: the API revokes every session on a password change and returns a fresh token pair
    // without the "must change password" mark — keep it, or the next call would still get 403.
    this.api.post<ChangePasswordResponseDto>('/auth/change-password', this.form.getRawValue()).pipe(
      tap({
        next: (tokens) => {
          this.auth.setTokens(tokens.accessToken, tokens.refreshToken);
          this.toast.success('Contraseña actualizada.');
          this.auth.loadCurrentUser();
          void this.router.navigateByUrl('/admin');
        },
        error: () => this.error.set('No se pudo cambiar la contraseña. Verifica la contraseña actual.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.saving.set(false));
  }
}
