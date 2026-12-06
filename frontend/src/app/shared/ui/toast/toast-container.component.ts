import { Component, inject } from '@angular/core';
import { ToastService } from './toast.service';

@Component({
  selector: 'shk-toast-container',
  templateUrl: './toast-container.component.html',
  styleUrl: './toast-container.component.css',
})
export class ToastContainerComponent {
  protected readonly toast = inject(ToastService);
}
