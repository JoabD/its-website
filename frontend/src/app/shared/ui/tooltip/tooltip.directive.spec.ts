import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { TooltipDirective } from './tooltip.directive';

@Component({
  imports: [TooltipDirective],
  template: `<button type="button" aria-label="Eliminar" [shkTooltip]="text()" [tooltipDelay]="0">x</button>`,
})
class HostComponent {
  readonly text = signal('Eliminar alumno');
}

describe('TooltipDirective', () => {
  function render() {
    TestBed.configureTestingModule({ imports: [HostComponent], providers: [provideZonelessChangeDetection()] });
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    return { fixture, button: (fixture.nativeElement as HTMLElement).querySelector('button')! };
  }

  const tick = () => new Promise((resolve) => setTimeout(resolve, 5));

  afterEach(() => document.querySelectorAll('.shk-tooltip').forEach((t) => t.remove()));

  it('shows a styled tooltip on hover, linked with aria-describedby, and hides it on leave', async () => {
    const { button } = render();
    button.dispatchEvent(new MouseEvent('mouseenter'));
    await tick();

    const tooltip = document.querySelector<HTMLElement>('.shk-tooltip')!;
    expect(tooltip.textContent).toBe('Eliminar alumno');
    expect(tooltip.getAttribute('role')).toBe('tooltip');
    expect(button.getAttribute('aria-describedby')).toBe(tooltip.id);

    button.dispatchEvent(new MouseEvent('mouseleave'));
    expect(document.querySelector('.shk-tooltip')).toBeNull();
    expect(button.hasAttribute('aria-describedby')).toBe(false);
  });

  it('opens on keyboard focus and closes with Escape', async () => {
    const { button } = render();
    button.dispatchEvent(new FocusEvent('focusin'));
    await tick();
    expect(document.querySelector('.shk-tooltip')).not.toBeNull();

    button.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    expect(document.querySelector('.shk-tooltip')).toBeNull();
  });

  it('does nothing when the text is empty', async () => {
    const { fixture, button } = render();
    fixture.componentInstance.text.set('');
    fixture.detectChanges();
    button.dispatchEvent(new MouseEvent('mouseenter'));
    await tick();
    expect(document.querySelector('.shk-tooltip')).toBeNull();
  });
});
