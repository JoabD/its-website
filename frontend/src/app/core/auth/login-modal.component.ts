import { Component, ElementRef, HostListener, inject, viewChild } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { AuthStore } from './auth.store';
import { LoginModalService } from './login-modal.service';
import { ButtonComponent } from '../../shared/ui/button/button.component';

/**
 * Modal de acceso global (montado una sola vez en app.html, fuera del router-outlet), en vez de
 * la antigua página `/admin/login` a pantalla completa. Se abre desde cualquier punto de la app
 * (botón "Acceder" del header público, o el authGuard cuando alguien intenta entrar a /admin sin
 * sesión) llamando a LoginModalService.open() — este componente solo reacciona a esa señal.
 * RN-07: login por correo electrónico + contraseña; el backend decide bloqueo/intentos fallidos,
 * este formulario solo refleja el mensaje de error que venga del dominio.
 */
@Component({
  selector: 'shk-login-modal',
  imports: [ReactiveFormsModule, ButtonComponent],
  templateUrl: './login-modal.component.html',
  styleUrl: './login-modal.component.css',
})
export class LoginModalComponent {
  private readonly fb = inject(NonNullableFormBuilder);
  protected readonly auth = inject(AuthStore);
  protected readonly loginModal = inject(LoginModalService);

  private readonly panel = viewChild<ElementRef<HTMLElement>>('panel');

  protected readonly form = this.fb.group({
    email: this.fb.control('', [Validators.required, Validators.email]),
    password: this.fb.control('', Validators.required),
  });

  @HostListener('document:keydown.escape')
  protected onEscape(): void {
    if (this.loginModal.isOpen()) {
      this.close();
    }
  }

  protected onBackdropClick(event: MouseEvent): void {
    if (!this.panel()?.nativeElement.contains(event.target as Node)) {
      this.close();
    }
  }

  protected close(): void {
    this.form.reset();
    this.loginModal.close();
  }

  protected submit(): void {
    if (this.form.invalid) return;
    const { email, password } = this.form.getRawValue();
    this.auth.login({ email, password });
  }
}
