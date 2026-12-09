import { Component, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError, finalize, switchMap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { ModalityDto, RegionAdminListItemDto } from '../../../api/schema';
import { PaginatorComponent } from '../../../shared/ui/paginator/paginator.component';
import { createPager } from '../../../shared/ui/paginator/pager';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { MODALITY_LABELS } from '../../../domain/models';

interface RegionDraft {
  readonly id: string;
  readonly name: string;
  readonly code: number;
  abbreviation: string;
  modalityScope: Set<ModalityDto>;
}

const ALL_MODALITIES: ModalityDto[] = ['Onsite', 'Online', 'Diploma'];

/**
 * Configuración → Regiones (§4 de la spec): permite reasignar qué modalidades sirve cada región
 * (ej. una región que era solo Virtual pasa a ofrecer también Presencial) y ajustar su abreviatura
 * de matrícula. Confirmado sin candado adicional: el cambio aplica de inmediato a solicitudes
 * nuevas, sin bloquear por solicitudes Pending en curso.
 */
@Component({
  selector: 'shk-regions-settings',
  imports: [ButtonComponent, PaginatorComponent],
  templateUrl: './regions-settings.component.html',
  styleUrl: './regions-settings.component.css',
})
export class RegionsSettingsComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly refreshTick = signal(0);

  protected readonly allModalities = ALL_MODALITIES;
  protected readonly savingId = signal<string | null>(null);

  private readonly regions = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() =>
        this.api.get<RegionAdminListItemDto[]>('/catalog/regions/admin').pipe(catchError(() => of<RegionAdminListItemDto[]>([]))),
      ),
    ),
    { initialValue: [] as RegionAdminListItemDto[] },
  );

  protected readonly drafts = signal<RegionDraft[]>([]);

  /** ADR-034: 10 por página. */
  protected readonly pager = createPager(() => this.drafts(), () => null);

  constructor() {
    toObservable(this.regions).subscribe((regions) => {
      this.drafts.set(
        regions.map((r) => ({ id: r.id, name: r.name, code: r.code, abbreviation: r.abbreviation, modalityScope: new Set(r.modalityScope) })),
      );
    });
  }

  protected modalityLabel(modality: ModalityDto): string {
    return MODALITY_LABELS[modality];
  }

  protected toggleModality(region: RegionDraft, modality: ModalityDto): void {
    if (region.modalityScope.has(modality)) region.modalityScope.delete(modality);
    else region.modalityScope.add(modality);
    this.drafts.set([...this.drafts()]);
  }

  protected save(region: RegionDraft): void {
    if (region.modalityScope.size === 0) {
      this.toast.error('Una región debe servir al menos una modalidad.');
      return;
    }
    if (!region.abbreviation.trim()) {
      this.toast.error('La abreviatura es requerida.');
      return;
    }

    this.savingId.set(region.id);
    this.api
      .put(`/catalog/regions/${region.id}`, { modalityScope: [...region.modalityScope], abbreviation: region.abbreviation.trim() })
      .pipe(
        catchError(() => {
          this.toast.error('No se pudo guardar la región.');
          return of(null);
        }),
        finalize(() => this.savingId.set(null)),
      )
      .subscribe((result) => {
        if (result === null) return;
        this.toast.success('Región actualizada.');
        this.refreshTick.update((n) => n + 1);
      });
  }
}
