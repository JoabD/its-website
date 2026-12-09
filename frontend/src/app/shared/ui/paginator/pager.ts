import { Signal, WritableSignal, computed, linkedSignal } from '@angular/core';

/** ADR-031/034: todas las listas del panel muestran 10 renglones por página. */
export const PAGE_SIZE = 10;

export interface Pager<T> {
  /** Página actual (1-based). Se reinicia a 1 cada vez que cambia `resetOn`. */
  readonly page: WritableSignal<number>;
  /** Renglones de la página visible. */
  readonly rows: Signal<T[]>;
  readonly total: Signal<number>;
  readonly pageSize: number;
}

/**
 * Paginación en el cliente sobre una lista ya filtrada. `resetOn` devuelve todo lo que, al cambiar,
 * debe regresar a la página 1 (filtros, búsqueda, los datos mismos). Si la página guardada queda
 * fuera de rango (p. ej. se eliminó el último renglón de la última página) se usa la última válida.
 */
export function createPager<T>(items: () => readonly T[], resetOn: () => unknown, pageSize = PAGE_SIZE): Pager<T> {
  const page = linkedSignal<unknown, number>({ source: resetOn, computation: () => 1 });
  const total = computed(() => items().length);
  const rows = computed(() => {
    const pageCount = Math.max(1, Math.ceil(total() / pageSize));
    const current = Math.min(Math.max(page(), 1), pageCount);
    const start = (current - 1) * pageSize;
    return items().slice(start, start + pageSize);
  });
  return { page, rows, total, pageSize };
}
