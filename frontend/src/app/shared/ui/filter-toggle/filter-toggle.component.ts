import { ChangeDetectionStrategy, Component, input, model } from '@angular/core';

/**
 * Botón «Filtros» para celular (ADR-035). Va dentro de una `.shk-filterbar.collapsible`: en pantallas
 * angostas la barra muestra solo la búsqueda (`label.grow`) y este botón; al tocarlo se despliegan los
 * demás filtros. En pantallas anchas el botón no se ve y la barra se muestra completa, como siempre.
 *
 * Uso: `<div class="shk-filterbar collapsible" [class.is-open]="filtersOpen()">
 *         <shk-filter-toggle [(open)]="filtersOpen" [active]="activeFilterCount()" /> …`
 */
@Component({
  selector: 'shk-filter-toggle',
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'shk-filter-toggle' },
  template: `
    <button type="button" [attr.aria-expanded]="open()" (click)="open.set(!open())">
      <i class="bi bi-sliders" aria-hidden="true"></i>
      <span>{{ open() ? 'Ocultar filtros' : 'Filtros' }}</span>
      @if (active() > 0) {
        <span class="badge" [attr.aria-label]="active() + ' filtros activos'">{{ active() }}</span>
      }
      <i class="bi chevron" [class.bi-chevron-down]="!open()" [class.bi-chevron-up]="open()" aria-hidden="true"></i>
    </button>
  `,
  styles: `
    :host {
      display: none;
    }

    @media (max-width: 639.98px) {
      :host {
        display: block;
        flex: 1 1 100%;
      }
    }

    button {
      display: flex;
      width: 100%;
      min-height: 2.75rem;
      align-items: center;
      gap: 0.5rem;
      border-radius: 0.6rem;
      border: 1px solid var(--shk-line, #e2e8f0);
      background: white;
      padding: 0 0.85rem;
      font-size: 0.9rem;
      font-weight: 600;
      letter-spacing: normal;
      text-transform: none;
      color: var(--shk-color-primary);
    }

    button[aria-expanded='true'] {
      border-color: var(--shk-color-accent);
    }

    .badge {
      display: inline-grid;
      min-width: 1.35rem;
      height: 1.35rem;
      place-items: center;
      border-radius: 999px;
      background: var(--shk-color-accent);
      padding: 0 0.35rem;
      font-size: 0.72rem;
      color: white;
    }

    .chevron {
      margin-left: auto;
      color: rgb(148 163 184);
    }
  `,
})
export class FilterToggleComponent {
  readonly open = model(false);
  readonly active = input(0);
}
