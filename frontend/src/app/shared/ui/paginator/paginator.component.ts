import { Component, computed, input, output } from '@angular/core';
import { PAGE_SIZE } from './pager';

/**
 * Paginador del panel (ADR-031/034): «1–10 de 24» + Anterior/Siguiente. Los botones se ocultan si
 * todo cabe en una página y el componente entero no se pinta si no hay renglones. Presentacional:
 * recibe `page`/`total` y emite la página nueva (normalmente con `createPager`).
 */
@Component({
  selector: 'shk-paginator',
  templateUrl: './paginator.component.html',
  styleUrl: './paginator.component.css',
})
export class PaginatorComponent {
  readonly page = input.required<number>();
  readonly total = input.required<number>();
  readonly pageSize = input(PAGE_SIZE);
  /** Para el aria-label: «Paginación de alumnos». */
  readonly label = input('Paginación');
  readonly pageChange = output<number>();

  protected readonly pageCount = computed(() => Math.max(1, Math.ceil(this.total() / this.pageSize())));
  protected readonly current = computed(() => Math.min(Math.max(this.page(), 1), this.pageCount()));

  protected readonly rangeLabel = computed(() => {
    const total = this.total();
    if (total === 0) return '';
    const start = (this.current() - 1) * this.pageSize() + 1;
    const end = Math.min(start + this.pageSize() - 1, total);
    return `${start}–${end} de ${total}`;
  });

  protected go(delta: number): void {
    const next = this.current() + delta;
    if (next >= 1 && next <= this.pageCount()) this.pageChange.emit(next);
  }
}
