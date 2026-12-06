import { Component, input } from '@angular/core';

export type ButtonVariant = 'primary' | 'secondary' | 'danger' | 'ghost';

@Component({
  selector: 'shk-button',
  templateUrl: './button.component.html',
  styleUrl: './button.component.css',
})
export class ButtonComponent {
  readonly variant = input<ButtonVariant>('primary');
  readonly type = input<'button' | 'submit'>('button');
  readonly disabled = input(false);
  readonly loading = input(false);

  protected variantClasses(): string {
    switch (this.variant()) {
      case 'primary':
        return 'bg-[var(--shk-color-accent)] text-[var(--shk-color-primary-dark)] shadow-sm hover:bg-[var(--shk-color-accent-dark)]';
      case 'secondary':
        return 'bg-transparent text-[var(--shk-color-primary)] border border-[var(--shk-color-primary)] hover:bg-[var(--shk-color-primary)]/5';
      case 'danger':
        return 'bg-red-600 text-white hover:bg-red-700';
      case 'ghost':
        return 'bg-transparent text-slate-700 hover:bg-slate-100';
    }
  }
}
