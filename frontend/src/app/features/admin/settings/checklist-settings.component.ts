import { Component, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError, finalize, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { ChecklistItemListItemDto } from '../../../api/schema';
import { IconComponent } from '../../../shared/ui/icon/icon.component';
import { TooltipDirective } from '../../../shared/ui/tooltip/tooltip.directive';
import { PaginatorComponent } from '../../../shared/ui/paginator/paginator.component';
import { createPager } from '../../../shared/ui/paginator/pager';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';

/**
 * Configuración → Documentos de inscripción (§3 de la spec): catálogo editable de qué documentos
 * pide el checklist del panel de revisión de admisiones. "Eliminar" desde aquí es desactivar
 * (nunca borra el historial de lo ya verificado en solicitudes con ese ítem todavía activo).
 * Catálogo vivo (opción A, confirmada): "completo" siempre se calcula contra los ítems activos.
 */
@Component({
  selector: 'shk-checklist-settings',
  imports: [ButtonComponent, IconComponent, TooltipDirective, PaginatorComponent],
  templateUrl: './checklist-settings.component.html',
  styleUrl: './checklist-settings.component.css',
})
export class ChecklistSettingsComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly refreshTick = signal(0);

  protected readonly newLabel = signal('');
  protected readonly creating = signal(false);
  protected readonly busyId = signal<string | null>(null);
  protected readonly editingId = signal<string | null>(null);
  protected readonly editingLabel = signal('');

  protected readonly items = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() =>
        this.api.get<ChecklistItemListItemDto[]>('/admissions/checklist-items').pipe(catchError(() => of<ChecklistItemListItemDto[]>([]))),
      ),
    ),
    { initialValue: [] as ChecklistItemListItemDto[] },
  );

  /** ADR-034: 10 por página; el orden (Subir/Bajar) sigue siendo sobre la lista completa. */
  protected readonly pager = createPager(() => this.items(), () => null);

  protected indexOf(item: ChecklistItemListItemDto): number {
    return this.items().indexOf(item);
  }

  protected create(): void {
    const label = this.newLabel().trim();
    if (!label) return;

    this.creating.set(true);
    this.api
      .post('/admissions/checklist-items', { label })
      .pipe(
        catchError(() => {
          this.toast.error('No se pudo agregar el documento.');
          return of(null);
        }),
        finalize(() => this.creating.set(false)),
      )
      .subscribe((result) => {
        if (result === null) return;
        this.newLabel.set('');
        this.toast.success('Documento agregado.');
        this.refreshTick.update((n) => n + 1);
      });
  }

  protected toggleActive(item: ChecklistItemListItemDto): void {
    this.busyId.set(item.id);
    this.api
      .patch(`/admissions/checklist-items/${item.id}/active`, { isActive: !item.isActive })
      .pipe(
        catchError(() => {
          this.toast.error('No se pudo actualizar el documento.');
          return of(null);
        }),
        finalize(() => this.busyId.set(null)),
      )
      .subscribe((result) => {
        if (result === null) return;
        this.refreshTick.update((n) => n + 1);
      });
  }

  protected startEdit(item: ChecklistItemListItemDto): void {
    this.editingId.set(item.id);
    this.editingLabel.set(item.label);
  }

  protected cancelEdit(): void {
    this.editingId.set(null);
    this.editingLabel.set('');
  }

  protected saveEdit(item: ChecklistItemListItemDto): void {
    const label = this.editingLabel().trim();
    if (!label) {
      this.toast.error('El nombre del documento es requerido.');
      return;
    }

    this.busyId.set(item.id);
    this.api
      .put(`/admissions/checklist-items/${item.id}`, { label, displayOrder: item.displayOrder })
      .pipe(
        catchError(() => {
          this.toast.error('No se pudo guardar el documento.');
          return of(null);
        }),
        finalize(() => this.busyId.set(null)),
      )
      .subscribe((result) => {
        if (result === null) return;
        this.cancelEdit();
        this.toast.success('Documento actualizado.');
        this.refreshTick.update((n) => n + 1);
      });
  }

  protected move(item: ChecklistItemListItemDto, direction: -1 | 1): void {
    const current = this.items();
    const index = current.findIndex((i) => i.id === item.id);
    const swapIndex = index + direction;
    if (swapIndex < 0 || swapIndex >= current.length) return;

    const other = current[swapIndex];
    if (!other) return;
    this.busyId.set(item.id);

    this.api
      .put(`/admissions/checklist-items/${item.id}`, { label: item.label, displayOrder: other.displayOrder })
      .pipe(
        switchMap(() => this.api.put(`/admissions/checklist-items/${other.id}`, { label: other.label, displayOrder: item.displayOrder })),
        catchError(() => {
          this.toast.error('No se pudo reordenar.');
          return of(null);
        }),
        finalize(() => this.busyId.set(null)),
      )
      .subscribe((result) => {
        if (result === null) return;
        this.refreshTick.update((n) => n + 1);
      });
  }
}
