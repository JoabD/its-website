import { Component, provideZonelessChangeDetection, signal } from '@angular/core';
import { TestBed } from '@angular/core/testing';
import { PaginatorComponent } from './paginator.component';
import { createPager } from './pager';

@Component({
  imports: [PaginatorComponent],
  template: `<shk-paginator [page]="pager.page()" [total]="pager.total()" (pageChange)="pager.page.set($event)" />`,
})
class HostComponent {
  readonly items = signal(Array.from({ length: 24 }, (_, i) => i + 1));
  readonly filter = signal('');
  readonly pager = createPager(() => this.items(), () => this.filter());
}

describe('PaginatorComponent + createPager (ADR-034)', () => {
  function render() {
    TestBed.configureTestingModule({ imports: [HostComponent], providers: [provideZonelessChangeDetection()] });
    const fixture = TestBed.createComponent(HostComponent);
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    return {
      fixture,
      host: fixture.componentInstance,
      range: () => el.querySelector('[data-testid="pager-range"]')?.textContent?.trim(),
      next: () => el.querySelector<HTMLButtonElement>('button[aria-label="Página siguiente"]')!,
      prev: () => el.querySelector<HTMLButtonElement>('button[aria-label="Página anterior"]')!,
      el,
    };
  }

  it('pages 10 at a time and resets when the source key changes', () => {
    const { fixture, host, range, next, prev } = render();
    expect(range()).toBe('1–10 de 24');
    expect(prev().disabled).toBe(true);
    expect(host.pager.rows()).toEqual([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]);

    next().click();
    fixture.detectChanges();
    next().click();
    fixture.detectChanges();
    expect(range()).toBe('21–24 de 24');
    expect(next().disabled).toBe(true);
    expect(host.pager.rows()).toEqual([21, 22, 23, 24]);

    host.filter.set('x');
    fixture.detectChanges();
    expect(range()).toBe('1–10 de 24');
  });

  it('clamps to the last page when rows disappear and hides itself when empty', () => {
    const { fixture, host, range, el } = render();
    host.pager.page.set(3);
    host.items.set([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11]);
    fixture.detectChanges();
    expect(host.pager.rows()).toEqual([11]);
    expect(range()).toBe('11–11 de 11');

    host.items.set([]);
    fixture.detectChanges();
    expect(el.querySelector('nav')).toBeNull();
  });
});
