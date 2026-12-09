import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { FilterToggleComponent } from './filter-toggle.component';

@Component({
  imports: [FilterToggleComponent],
  template: `<shk-filter-toggle [(open)]="open" [active]="active()" />`,
})
class HostComponent {
  readonly open = signal(false);
  readonly active = signal(0);
}

describe('FilterToggleComponent (ADR-035)', () => {
  it('toggles the open state and shows how many filters are active', () => {
    TestBed.configureTestingModule({ imports: [HostComponent], providers: [provideZonelessChangeDetection()] });
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const button = el.querySelector('button')!;

    expect(button.getAttribute('aria-expanded')).toBe('false');
    expect(button.textContent).toContain('Filtros');
    expect(el.querySelector('.badge')).toBeNull();

    fixture.componentInstance.active.set(2);
    button.click();
    fixture.detectChanges();
    expect(fixture.componentInstance.open()).toBe(true);
    expect(button.getAttribute('aria-expanded')).toBe('true');
    expect(button.textContent).toContain('Ocultar filtros');
    expect(el.querySelector('.badge')!.textContent!.trim()).toBe('2');
  });
});
