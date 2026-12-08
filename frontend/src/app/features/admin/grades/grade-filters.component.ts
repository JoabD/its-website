import { Component, computed, input, output } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { ModalityDto, RegionListItemDto } from '../../../api/schema';
import { planForModality, termUnit } from '../../../domain/grades';

export interface GradeFilters {
  readonly modality: ModalityDto;
  readonly regionId: string | null;
  readonly term: number;
  readonly search: string;
}

/**
 * Filtros de Calificaciones en cascada: Modalidad → Región → Cuatrimestre (Virtual) / Semestre
 * (Presencial) + búsqueda. Componente de presentación: recibe el valor y emite el siguiente.
 */
@Component({
  selector: 'shk-grade-filters',
  imports: [FormsModule],
  templateUrl: './grade-filters.component.html',
  styleUrl: './grade-filters.component.css',
})
export class GradeFiltersComponent {
  readonly value = input.required<GradeFilters>();
  readonly regions = input.required<RegionListItemDto[]>();
  readonly valueChange = output<GradeFilters>();

  protected readonly terms = [1, 2, 3, 4, 5, 6];
  protected readonly unit = computed(() => termUnit(planForModality(this.value().modality)));

  protected set<K extends keyof GradeFilters>(key: K, next: GradeFilters[K]): void {
    this.valueChange.emit({ ...this.value(), [key]: next });
  }
}
