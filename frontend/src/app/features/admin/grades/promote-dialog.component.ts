import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError, map, startWith, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import {
  ModalityDto,
  StudyPlanDto,
  PromoteGroupRequestDto,
  PromoteGroupResponseDto,
  PromotionPreviewResponseDto,
  RegionListItemDto,
} from '../../../api/schema';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { formatGrade } from '../../../domain/grades';

type PreviewState =
  | { readonly status: 'loading' }
  | { readonly status: 'error'; readonly message: string }
  | { readonly status: 'ready'; readonly data: PromotionPreviewResponseDto };

/**
 * Promover (RN-27/RN-29/RN-32, ADR-021): primero una vista previa — quién sube, quién egresa y qué
 * materias se registrarán como "no presentó" (7.0) —; luego, con confirmación explícita, una sola
 * operación que congela las boletas, promueve e inscribe al siguiente término. Puede limitarse a la
 * región filtrada o abarcar todas las regiones de la modalidad.
 */
@Component({
  selector: 'shk-promote-dialog',
  imports: [ButtonComponent],
  templateUrl: './promote-dialog.component.html',
  styleUrl: './promote-dialog.component.css',
})
export class PromoteDialogComponent extends SubscriberComponent implements OnInit {
  readonly modality = input.required<ModalityDto>();
  readonly regionId = input<string | null>(null);
  readonly plan = input.required<StudyPlanDto>();
  readonly term = input.required<number>();
  readonly regions = input<RegionListItemDto[]>([]);
  readonly closed = output<void>();
  readonly promoted = output<void>();

  private readonly api = inject(ApiClient);

  /** null = todas las regiones de la modalidad. */
  protected readonly scopeRegionId = signal<string | null>(null);
  protected readonly acknowledged = signal(false);
  protected readonly promoting = signal(false);
  protected readonly error = signal<string | null>(null);
  protected readonly result = signal<PromoteGroupResponseDto | null>(null);

  protected readonly format = formatGrade;

  protected readonly filteredRegionName = computed(() => this.regions().find((r) => r.id === this.regionId())?.name ?? 'la región filtrada');

  protected readonly scopeLabel = computed(() => {
    const id = this.scopeRegionId();
    return id ? (this.regions().find((r) => r.id === id)?.name ?? 'la región seleccionada') : 'todas las regiones';
  });

  protected readonly previewState = toSignal(
    toObservable(this.scopeRegionId).pipe(
      switchMap((regionId) =>
        this.api
          .get<PromotionPreviewResponseDto>('/academic/promotion/preview', { modality: this.modality(), regionId, plan: this.plan(), term: this.term() })
          .pipe(
            map((data): PreviewState => ({ status: 'ready', data })),
            catchError((error) => of<PreviewState>({ status: 'error', message: error?.error?.detail ?? 'No se pudo calcular la vista previa.' })),
            startWith<PreviewState>({ status: 'loading' }),
          ),
      ),
    ),
    { initialValue: { status: 'loading' } as PreviewState },
  );

  protected readonly preview = computed(() => {
    const state = this.previewState();
    return state.status === 'ready' ? state.data : null;
  });

  protected readonly previewError = computed(() => {
    const state = this.previewState();
    return state.status === 'error' ? state.message : null;
  });

  protected readonly graduating = computed(() => this.preview()?.students.filter((s) => s.willGraduate).length ?? 0);

  ngOnInit(): void {
    this.scopeRegionId.set(this.regionId());
  }

  protected setScope(regionId: string | null): void {
    this.acknowledged.set(false);
    this.scopeRegionId.set(regionId);
  }

  protected promote(): void {
    if (!this.acknowledged() || !this.preview()) return;
    const body: PromoteGroupRequestDto = { modality: this.modality(), regionId: this.scopeRegionId(), term: this.term(), plan: this.plan() };
    this.error.set(null);
    this.promoting.set(true);
    this.subs.sink = this.api
      .post<PromoteGroupResponseDto>('/academic/promotion', body)
      .pipe(
        tap({
          next: (result) => this.result.set(result),
          error: (error) => this.error.set(error?.error?.detail ?? 'No se pudo completar la promoción.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.promoting.set(false));
  }

  protected finish(): void {
    if (this.result()) this.promoted.emit();
    else this.closed.emit();
  }
}
