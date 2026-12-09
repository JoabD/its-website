import { Component, computed, input } from '@angular/core';

/**
 * Iconos de trazo del panel (ADR-028/034): los mismos que la píldora de acciones de Calificaciones,
 * reunidos en un solo lugar para no copiar SVG en cada pantalla. Heredan el color (`currentColor`)
 * y el tamaño del contenedor (`.shk-row-action svg` → 1.1rem). Decorativos: el botón que los
 * contiene lleva su propio `aria-label`.
 */
export type IconName =
  | 'book'
  | 'download'
  | 'edit-user'
  | 'edit'
  | 'user-off'
  | 'restore'
  | 'trash'
  | 'key'
  | 'power'
  | 'eye'
  | 'check'
  | 'close'
  | 'cash'
  | 'calendar'
  | 'pin'
  | 'list';

const PATHS: Record<IconName, readonly string[]> = {
  book: ['M4 5.5A2.5 2.5 0 0 1 6.5 3H20v15H6.5A2.5 2.5 0 0 0 4 20.5v-15Z', 'M4 20.5A2.5 2.5 0 0 1 6.5 18H20v3H6.5', 'M9 8h7M9 11.5h5'],
  download: ['M14 3H7a2 2 0 0 0-2 2v14a2 2 0 0 0 2 2h10a2 2 0 0 0 2-2V8l-5-5Z', 'M14 3v5h5', 'M12 11v6', 'm9.5 14.5 2.5 2.5 2.5-2.5'],
  'edit-user': [
    'M13 7.5a3.5 3.5 0 1 1-7 0 3.5 3.5 0 0 1 7 0Z',
    'M3 20a6.5 6.5 0 0 1 9.6-5.7',
    'M15 20.5V18l4.2-4.2a1.77 1.77 0 0 1 2.5 2.5L17.5 20.5H15Z',
  ],
  edit: ['M4 20h4L18.5 9.5a2.12 2.12 0 0 0-3-3L5 17v3Z', 'm13.5 8.5 3 3', 'M14 20h6'],
  'user-off': ['M13 7.5a3.5 3.5 0 1 1-7 0 3.5 3.5 0 0 1 7 0Z', 'M3 20a6.5 6.5 0 0 1 11-4.7', 'M16 18h6'],
  restore: ['M4 12a8 8 0 1 0 2.3-5.6', 'M4 4v4.5h4.5'],
  trash: ['M4 7h16', 'M9 7V4.5h6V7', 'M6.5 7l.8 12a2 2 0 0 0 2 1.9h5.4a2 2 0 0 0 2-1.9l.8-12', 'M10.5 11v6M13.5 11v6'],
  key: ['M14.5 9.5a4 4 0 1 1-8 0 4 4 0 0 1 8 0Z', 'M13.4 12.4 20 19', 'm17 16 2-2', 'm19 18 1.5-1.5'],
  power: ['M12 3v8', 'M6.3 6.6a8 8 0 1 0 11.4 0'],
  eye: ['M2.5 12S6 5.5 12 5.5 21.5 12 21.5 12 18 18.5 12 18.5 2.5 12 2.5 12Z', 'M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z'],
  check: ['m5 12.5 4.5 4.5L19 7.5'],
  close: ['M6 6l12 12M18 6 6 18'],
  cash: ['M3 7h18v10H3z', 'M15 12a3 3 0 1 1-6 0 3 3 0 0 1 6 0Z', 'M6 10v4M18 10v4'],
  calendar: ['M4 6.5A1.5 1.5 0 0 1 5.5 5h13A1.5 1.5 0 0 1 20 6.5v12a1.5 1.5 0 0 1-1.5 1.5h-13A1.5 1.5 0 0 1 4 18.5v-12Z', 'M4 10h16', 'M8 3v4M16 3v4'],
  pin: ['M12 21s-6.5-5.4-6.5-11a6.5 6.5 0 0 1 13 0C18.5 15.6 12 21 12 21Z', 'M14.5 10a2.5 2.5 0 1 1-5 0 2.5 2.5 0 0 1 5 0Z'],
  list: ['M9 6h11M9 12h11M9 18h11', 'M4.5 6h.01M4.5 12h.01M4.5 18h.01'],
};

@Component({
  selector: 'shk-icon',
  template: `<svg viewBox="0 0 24 24" aria-hidden="true" focusable="false">
    @for (d of paths(); track $index) {
      <path [attr.d]="d" />
    }
  </svg>`,
  styles: `
    :host {
      display: inline-grid;
      place-items: center;
      line-height: 0;
    }
    svg {
      width: var(--shk-icon-size, 1.1rem);
      height: var(--shk-icon-size, 1.1rem);
      fill: none;
      stroke: currentColor;
      stroke-width: 1.7;
      stroke-linecap: round;
      stroke-linejoin: round;
    }
  `,
})
export class IconComponent {
  readonly name = input.required<IconName>();
  protected readonly paths = computed(() => PATHS[this.name()]);
}
