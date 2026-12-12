import { Component, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { combineLatest, of } from 'rxjs';
import { catchError, debounceTime, distinctUntilChanged, finalize, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { AuthStore } from '../../../core/auth/auth.store';
import { ApplicationListItemDto, PagedResultDto } from '../../../api/schema';
import { FormsModule } from '@angular/forms';
import { IconComponent } from '../../../shared/ui/icon/icon.component';
import { TooltipDirective } from '../../../shared/ui/tooltip/tooltip.directive';
import { PaginatorComponent } from '../../../shared/ui/paginator/paginator.component';
import { PAGE_SIZE } from '../../../shared/ui/paginator/pager';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { ApplicationReviewDrawerComponent } from './review-drawer.component';
import { APPLICATION_STATUS_LABELS, ApplicationStatus, MODALITY_LABELS, Modality } from '../../../domain/models';

type StatusTab = ApplicationStatus | 'All';

const STATUS_TABS: { value: StatusTab; label: string }[] = [
  { value: 'Pending', label: 'Pendientes' },
  { value: 'Approved', label: 'Aprobadas' },
  { value: 'Rejected', label: 'Rechazadas' },
  { value: 'All', label: 'Todas' },
];

/**
 * Bandeja de admisiones (estilo Gmail): fila con acciones que aparecen al pasar el mouse en vez de
 * botones siempre visibles — "Revisar" abre el drawer con la ficha completa + checklist; "Aprobar"
 * es la vía rápida que se infiere de tener ya toda la documentación (RN de producto: NO valida el
 * checklist); "Eliminar" solo existe mientras la solicitud sigue pendiente (una vez decidida es un
 * registro histórico, no se puede borrar — ver AdmissionApplication.IsDeletable en el dominio).
 *
 * Las acciones también quedan visibles a opacidad completa en pantallas táctiles (sin hover), y
 * con foco de teclado, para no esconder funcionalidad a quien no usa mouse.
 */
@Component({
  selector: 'shk-admissions',
  imports: [FormsModule, IconComponent, TooltipDirective, PaginatorComponent, ApplicationReviewDrawerComponent, DatePipe],
  templateUrl: './admissions.component.html',
  styleUrl: './admissions.component.css',
})
export class AdmissionsComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  /** ADR-038: deleting applications stays with the global administrator (the server enforces it). */
  protected readonly canDelete = inject(AuthStore).role() === 'Administrator';

  protected readonly statusTabs = STATUS_TABS;

  protected readonly page = signal(1);
  protected readonly statusFilter = signal<StatusTab>('Pending');
  protected readonly searchText = signal('');
  protected readonly refreshTick = signal(0);
  protected readonly busyId = signal<string | null>(null);
  protected readonly reviewingId = signal<string | null>(null);

  /** ADR-034: 10 por página (paginación en el servidor). */
  private readonly pageSize = PAGE_SIZE;

  private readonly search$ = toObservable(this.searchText).pipe(debounceTime(350), distinctUntilChanged());

  protected readonly result = toSignal(
    combineLatest([toObservable(this.page), toObservable(this.statusFilter), this.search$, toObservable(this.refreshTick)]).pipe(
      switchMap(([page, status, search]) =>
        this.api
          .get<PagedResultDto<ApplicationListItemDto>>('/admissions/applications', {
            status: status === 'All' ? null : status,
            search: search || null,
            page,
            pageSize: this.pageSize,
          })
          .pipe(
            catchError(() =>
              of<PagedResultDto<ApplicationListItemDto>>({ items: [], page: 1, pageSize: this.pageSize, totalItems: 0, totalPages: 0 }),
            ),
          ),
      ),
    ),
    { initialValue: null },
  );

  protected onSearch(value: string): void {
    this.searchText.set(value);
    this.page.set(1);
  }

  protected onStatusChange(status: StatusTab): void {
    this.statusFilter.set(status);
    this.page.set(1);
  }

  protected modalityLabel(modality: Modality): string {
    return MODALITY_LABELS[modality];
  }

  protected statusLabel(status: ApplicationStatus): string {
    return APPLICATION_STATUS_LABELS[status];
  }

  protected statusTone(status: ApplicationStatus): string {
    return status === 'Approved' ? 'is-success' : status === 'Rejected' ? 'is-danger' : 'is-warning';
  }

  /** Purga automática a 30 días de decidida (spec confirmada, sin excepción manual) — solo
   * informativo, nunca una acción. Null mientras la solicitud sigue Pending. */
  protected daysUntilPurge(purgeScheduledAtUtc: string | null): number | null {
    if (!purgeScheduledAtUtc) return null;
    const diffMs = new Date(purgeScheduledAtUtc).getTime() - Date.now();
    return Math.max(0, Math.ceil(diffMs / (1000 * 60 * 60 * 24)));
  }

  protected quickApprove(application: ApplicationListItemDto): void {
    const confirmed = window.confirm(
      `¿Confirmas que ya tienes toda la documentación de ${application.applicantName}? Esta acción no revisa el checklist.`,
    );
    if (!confirmed) return;

    this.busyId.set(application.id);
    this.api
      .post(`/admissions/applications/${application.id}/approve`, { viaQuickAction: true })
      .pipe(
        catchError(() => {
          this.toast.error('No se pudo aprobar la solicitud.');
          return of(null);
        }),
        finalize(() => this.busyId.set(null)),
      )
      .subscribe((result) => {
        if (result === null) return;
        this.toast.success('Solicitud aprobada.');
        this.refreshTick.update((n) => n + 1);
      });
  }

  protected remove(application: ApplicationListItemDto): void {
    const confirmed = window.confirm(`¿Eliminar la solicitud de ${application.applicantName}? Esta acción no se puede deshacer.`);
    if (!confirmed) return;

    this.busyId.set(application.id);
    this.api
      .delete(`/admissions/applications/${application.id}`)
      .pipe(
        catchError(() => {
          this.toast.error('No se pudo eliminar la solicitud.');
          return of(null);
        }),
        finalize(() => this.busyId.set(null)),
      )
      .subscribe((result) => {
        if (result === null) return;
        this.toast.success('Solicitud eliminada.');
        this.refreshTick.update((n) => n + 1);
      });
  }
}
