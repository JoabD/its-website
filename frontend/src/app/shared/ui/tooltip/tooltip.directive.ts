import { DOCUMENT } from '@angular/common';
import { DestroyRef, Directive, ElementRef, Renderer2, inject, input } from '@angular/core';

export type TooltipPlacement = 'top' | 'bottom';

let nextId = 0;

/**
 * Tooltip propio (ADR-028), en lugar del `title` nativo: fondo azul marino, texto blanco, flecha,
 * un pequeño retraso y posición fija calculada sobre el elemento (se voltea hacia abajo si no cabe
 * arriba y nunca se sale de la ventana). Aparece con el mouse y con el foco del teclado, se cierra
 * con Escape, al hacer clic o al hacer scroll, y mientras está visible el elemento queda enlazado por
 * `aria-describedby`. Se monta en `document.body` para que no lo recorten contenedores con
 * `overflow` (la matriz tiene scroll propio). Los estilos viven en `styles.scss` (`.shk-tooltip`).
 *
 * Uso: `<button shkTooltip="Descargar boleta" tooltipPlacement="bottom">`.
 *
 * En pantallas táctiles (ADR-035) un toque NO muestra el tooltip (antes parpadeaba con el foco que
 * deja el toque); se muestra con una pulsación larga y se oculta solo al soltar, sin ejecutar la acción.
 */
@Directive({
  selector: '[shkTooltip]',
  host: {
    '(mouseenter)': 'scheduleShow()',
    '(mouseleave)': 'hide()',
    '(focusin)': 'scheduleShow(0)',
    '(focusout)': 'hide()',
    '(keydown.escape)': 'hide()',
    '(pointerover)': 'onPointerOver($event)',
    '(pointerdown)': 'onPointerDown($event)',
    '(pointerup)': 'onPointerEnd()',
    '(pointercancel)': 'onPointerEnd()',
    '(contextmenu)': 'onContextMenu($event)',
    '(click)': 'hide()',
  },
})
export class TooltipDirective {
  readonly shkTooltip = input<string | null | undefined>('');
  readonly tooltipPlacement = input<TooltipPlacement>('top');
  readonly tooltipDelay = input(220);

  private readonly host = inject<ElementRef<HTMLElement>>(ElementRef);
  private readonly renderer = inject(Renderer2);
  private readonly document = inject(DOCUMENT);
  private readonly id = `shk-tooltip-${++nextId}`;
  private bubble: HTMLElement | null = null;
  private timer: ReturnType<typeof setTimeout> | null = null;
  private readonly onScroll = () => this.hide();
  /** Último puntero fue táctil (o lápiz): ignora el foco/mouseenter emulados por el navegador. */
  private touch = false;
  private longPressShown = false;
  private longPressTimer: ReturnType<typeof setTimeout> | null = null;

  constructor() {
    // En fase de captura, para ganarle al (click) de la plantilla del botón.
    const onClick = (event: Event) => this.onClick(event);
    this.host.nativeElement.addEventListener('click', onClick, true);
    inject(DestroyRef).onDestroy(() => {
      this.host.nativeElement.removeEventListener('click', onClick, true);
      this.clearLongPress();
      this.hide();
    });
  }

  protected scheduleShow(delay = this.tooltipDelay()): void {
    this.clearTimer();
    if (!this.shkTooltip() || this.touch) return;
    this.timer = setTimeout(() => this.show(), delay);
  }

  /** Visible para pruebas y para quien quiera abrirlo a mano. */
  show(): void {
    this.clearTimer();
    const text = this.shkTooltip();
    if (!text) return;
    if (!this.bubble) {
      const bubble = this.renderer.createElement('div') as HTMLElement;
      this.renderer.addClass(bubble, 'shk-tooltip');
      this.renderer.setAttribute(bubble, 'role', 'tooltip');
      this.renderer.setAttribute(bubble, 'id', this.id);
      this.renderer.appendChild(this.document.body, bubble);
      this.bubble = bubble;
      this.document.addEventListener('scroll', this.onScroll, true);
    }
    this.bubble.textContent = text;
    this.renderer.setAttribute(this.host.nativeElement, 'aria-describedby', this.id);
    this.position(this.bubble);
    this.renderer.addClass(this.bubble, 'visible');
  }

  hide(): void {
    this.clearTimer();
    if (!this.bubble) return;
    this.document.removeEventListener('scroll', this.onScroll, true);
    this.renderer.removeAttribute(this.host.nativeElement, 'aria-describedby');
    this.bubble.remove();
    this.bubble = null;
  }

  private position(bubble: HTMLElement): void {
    const gap = 8;
    const margin = 6;
    const anchor = this.host.nativeElement.getBoundingClientRect();
    const { width, height } = bubble.getBoundingClientRect();
    const viewportWidth = this.document.documentElement.clientWidth;

    let placement = this.tooltipPlacement();
    if (placement === 'top' && anchor.top - height - gap < margin) placement = 'bottom';

    const centerX = anchor.left + anchor.width / 2;
    const left = Math.min(Math.max(centerX - width / 2, margin), Math.max(margin, viewportWidth - width - margin));
    const top = placement === 'top' ? anchor.top - height - gap : anchor.bottom + gap;

    bubble.dataset['placement'] = placement;
    bubble.style.left = `${Math.round(left)}px`;
    bubble.style.top = `${Math.round(top)}px`;
    bubble.style.setProperty('--shk-tooltip-arrow-x', `${Math.round(centerX - left)}px`);
  }

  /** Llega antes que mouseenter/focus: así un mouse real vuelve a mostrar tooltips tras usar el dedo. */
  protected onPointerOver(event: PointerEvent): void {
    this.touch = event.pointerType !== 'mouse';
  }

  protected onPointerDown(event: PointerEvent): void {
    this.touch = event.pointerType !== 'mouse';
    if (!this.touch) return;
    this.longPressShown = false;
    this.clearLongPress();
    this.longPressTimer = setTimeout(() => {
      this.longPressShown = true;
      this.show();
    }, 450);
  }

  protected onPointerEnd(): void {
    this.clearLongPress();
    if (this.longPressShown) setTimeout(() => this.hide(), 1200);
  }

  protected onContextMenu(event: Event): void {
    if (this.touch) event.preventDefault();
  }

  /** Tras una pulsación larga el toque solo mostró la ayuda: no ejecuta la acción. */
  private onClick(event: Event): void {
    if (!this.longPressShown) return;
    event.preventDefault();
    event.stopImmediatePropagation();
    this.longPressShown = false;
  }

  private clearLongPress(): void {
    if (this.longPressTimer !== null) {
      clearTimeout(this.longPressTimer);
      this.longPressTimer = null;
    }
  }

  private clearTimer(): void {
    if (this.timer !== null) {
      clearTimeout(this.timer);
      this.timer = null;
    }
  }
}
