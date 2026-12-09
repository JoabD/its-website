import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TooltipDirective } from './tooltip.directive';

@Component({
  imports: [TooltipDirective],
  template: `<button type="button" aria-label="Eliminar" shkTooltip="Eliminar alumno" [tooltipDelay]="0" (click)="clicks.update((n) => n + 1)">x</button>`,
})
class TouchHostComponent {
  readonly clicks = signal(0);
}

/** jsdom no siempre trae PointerEvent: un Event con pointerType basta para el directivo. */
function pointer(type: string, pointerType: 'touch' | 'mouse'): Event {
  return Object.assign(new Event(type, { bubbles: true }), { pointerType });
}

describe('TooltipDirective on touch screens (ADR-035)', () => {
  function render() {
    TestBed.configureTestingModule({ imports: [TouchHostComponent], providers: [provideZonelessChangeDetection()] });
    const fixture = TestBed.createComponent(TouchHostComponent);
    fixture.detectChanges();
    return { host: fixture.componentInstance, button: (fixture.nativeElement as HTMLElement).querySelector('button')! };
  }

  const wait = (ms: number) => new Promise((resolve) => setTimeout(resolve, ms));

  afterEach(() => document.querySelectorAll('.shk-tooltip').forEach((t) => t.remove()));

  it('does not flash the tooltip on a quick tap and runs the action', async () => {
    const { host, button } = render();
    button.dispatchEvent(pointer('pointerdown', 'touch'));
    button.dispatchEvent(new MouseEvent('mouseenter'));
    button.dispatchEvent(new FocusEvent('focusin'));
    button.dispatchEvent(pointer('pointerup', 'touch'));
    button.click();
    await wait(20);

    expect(document.querySelector('.shk-tooltip')).toBeNull();
    expect(host.clicks()).toBe(1);
  });

  it('shows the tooltip on a long press without running the action', async () => {
    const { host, button } = render();
    button.dispatchEvent(pointer('pointerdown', 'touch'));
    await wait(500);
    expect(document.querySelector('.shk-tooltip')?.textContent).toBe('Eliminar alumno');

    button.dispatchEvent(pointer('pointerup', 'touch'));
    button.click();
    expect(host.clicks()).toBe(0);

    // El siguiente toque normal sí ejecuta la acción.
    button.dispatchEvent(pointer('pointerdown', 'touch'));
    button.dispatchEvent(pointer('pointerup', 'touch'));
    button.click();
    expect(host.clicks()).toBe(1);
  });

  it('still shows on mouse hover after a touch interaction', async () => {
    const { button } = render();
    button.dispatchEvent(pointer('pointerdown', 'touch'));
    button.dispatchEvent(pointer('pointerup', 'touch'));
    button.dispatchEvent(pointer('pointerover', 'mouse'));
    button.dispatchEvent(new MouseEvent('mouseenter'));
    await wait(10);
    expect(document.querySelector('.shk-tooltip')).not.toBeNull();
  });
});
