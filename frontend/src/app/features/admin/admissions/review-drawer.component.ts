import { Component, ElementRef, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { DatePipe } from '@angular/common';
import { of } from 'rxjs';
import { catchError, finalize } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { ApplicationDetailDto, ApproveApplicationResponseDto, ChecklistItemStateDto } from '../../../api/schema';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { BadgeComponent, BadgeTone } from '../../../shared/ui/badge/badge.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { SwipeToCloseDirective } from '../../../shared/gestures/swipe-to-close.directive';
import { APPLICATION_STATUS_LABELS, ApplicationStatus, MODALITY_LABELS, Modality } from '../../../domain/models';

/**
 * Panel de revisión (estilo drawer, spec §2.2): ficha completa + checklist dinámico (catálogo vivo
 * de Configuración → Documentos de inscripción) antes de poder inscribir. Vive como hijo embebido
 * de AdmissionsComponent — no es una ruta propia — para que abrir/cerrar sea instantáneo y no
 * pierda el estado de la bandeja (página, filtro, búsqueda) detrás.
 *
 * Detalles de UX definidos en la spec y confirmados por el usuario:
 *  - Encabezado y pie fijos, cuerpo con scroll.
 *  - El checklist se autoguarda en cada click (sin botón "Guardar"), con un check discreto que se
 *    desvanece en vez de un toast por cada marca — los toasts se reservan para la decisión final.
 *  - Contador en vivo "X de Y documentos verificados".
 *  - "Rechazar" revela el campo de motivo solo cuando se va a usar, para mantener el panel limpio.
 *  - Skeleton mientras carga (no un spinner genérico), Esc cierra, foco regresa a quien abrió el drawer.
 *  - Ancho completo en pantallas angostas (w-full + max-w-xl: en móvil el ancho de la ventana manda).
 */
@Component({
  selector: 'shk-application-review-drawer',
  imports: [ButtonComponent, BadgeComponent, DatePipe, SwipeToCloseDirective],
  templateUrl: './review-drawer.component.html',
  styleUrl: './review-drawer.component.css',
})
export class ApplicationReviewDrawerComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly panelRef = viewChild<ElementRef<HTMLElement>>('panel');

  readonly applicationId = input<string | null>(null);
  readonly close = output<void>();
  readonly decided = output<void>();

  protected readonly loading = signal(false);
  protected readonly loadError = signal(false);
  protected readonly deciding = signal(false);
  protected readonly savingChecklist = signal(false);
  protected readonly detail = signal<ApplicationDetailDto | null>(null);
  protected readonly checklistItems = signal<ChecklistItemStateDto[]>([]);
  protected readonly justSavedId = signal<string | null>(null);
  protected readonly rejecting = signal(false);
  protected readonly rejectReason = signal('');

  protected readonly checkedCount = () => this.checklistItems().filter((i) => i.checked).length;
  protected readonly checklistComplete = () => this.checklistItems().every((i) => i.checked);

  private lastFocusedElement: HTMLElement | null = null;
  private justSavedTimeout?: ReturnType<typeof setTimeout>;

  constructor() {
    effect(() => {
      const id = this.applicationId();
      if (!id) {
        if (this.lastFocusedElement) {
          this.lastFocusedElement.focus();
          this.lastFocusedElement = null;
        }
        this.detail.set(null);
        this.rejecting.set(false);
        this.rejectReason.set('');
        return;
      }

      this.lastFocusedElement = (document.activeElement as HTMLElement) ?? null;
      this.rejecting.set(false);
      this.rejectReason.set('');
      this.load();
      queueMicrotask(() => this.panelRef()?.nativeElement.focus());
    });
  }

  protected load(): void {
    const id = this.applicationId();
    if (!id) return;

    this.loading.set(true);
    this.loadError.set(false);
    this.api
      .get<ApplicationDetailDto>(`/admissions/applications/${id}`)
      .pipe(
        catchError(() => of(null)),
        finalize(() => this.loading.set(false)),
      )
      .subscribe((result) => {
        this.detail.set(result);
        this.loadError.set(!result);
        if (result) this.checklistItems.set(result.checklist.items);
      });
  }

  protected modalityLabel(modality: Modality): string {
    return MODALITY_LABELS[modality];
  }

  protected statusLabel(status: ApplicationStatus): string {
    return APPLICATION_STATUS_LABELS[status];
  }

  protected statusTone(status: ApplicationStatus): BadgeTone {
    return status === 'Approved' ? 'success' : status === 'Rejected' ? 'danger' : 'warning';
  }

  protected toggleChecklist(itemId: string, checked: boolean): void {
    const id = this.applicationId();
    if (!id) return;

    const previous = this.checklistItems();
    const next = previous.map((i) => (i.id === itemId ? { ...i, checked } : i));
    this.checklistItems.set(next);
    this.savingChecklist.set(true);

    this.api
      .patch(`/admissions/applications/${id}/checklist`, { checkedItemIds: next.filter((i) => i.checked).map((i) => i.id) })
      .pipe(
        catchError(() => {
          this.checklistItems.set(previous);
          this.toast.error('No se pudo guardar el checklist.');
          return of(null);
        }),
        finalize(() => this.savingChecklist.set(false)),
      )
      .subscribe((result) => {
        if (result === null) return;
        clearTimeout(this.justSavedTimeout);
        this.justSavedId.set(itemId);
        this.justSavedTimeout = setTimeout(() => this.justSavedId.set(null), 1400);
      });
  }

  protected cancelReject(): void {
    this.rejecting.set(false);
    this.rejectReason.set('');
  }

  protected approve(): void {
    const id = this.applicationId();
    if (!id || !this.checklistComplete()) return;

    this.deciding.set(true);
    this.api
      .post<ApproveApplicationResponseDto>(`/admissions/applications/${id}/approve`, { viaQuickAction: false })
      .pipe(
        catchError(() => {
          this.toast.error('No se pudo inscribir al solicitante.');
          return of(null);
        }),
        finalize(() => this.deciding.set(false)),
      )
      .subscribe((response) => {
        if (!response) return;
        this.toast.success(`Solicitante inscrito. Matrícula ${response.matricula}.`);
        this.decided.emit();
        this.close.emit();
      });
  }

  protected reject(): void {
    const id = this.applicationId();
    if (!id) return;

    const reason = this.rejectReason().trim();
    if (!reason) {
      this.toast.error('Escribe un motivo para rechazar.');
      return;
    }

    this.deciding.set(true);
    this.api
      .post(`/admissions/applications/${id}/reject`, { reason })
      .pipe(
        catchError(() => {
          this.toast.error('No se pudo rechazar la solicitud.');
          return of(null);
        }),
        finalize(() => this.deciding.set(false)),
      )
      .subscribe((result) => {
        if (result === null) return;
        this.toast.success('Solicitud rechazada.');
        this.decided.emit();
        this.close.emit();
      });
  }
}
