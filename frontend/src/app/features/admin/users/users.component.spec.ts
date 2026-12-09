import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { UserListItemDto } from '../../../api/schema';
import { UsersComponent } from './users.component';

function staff(i: number, overrides: Partial<UserListItemDto> = {}): UserListItemDto {
  return {
    id: `u${i}`,
    enrollmentNumber: i,
    matricula: null,
    fullName: `Persona ${String(i).padStart(2, '0')}`,
    email: `p${i}@example.test`,
    phone: null,
    role: 'Teacher',
    extraRoles: [],
    status: 'Active',
    regionName: null,
    modality: null,
    currentTerm: null,
    plan: null,
    teachingRegionNames: [],
    ...overrides,
  };
}

describe('UsersComponent (ADR-034)', () => {
  beforeAll(() => {
    window.matchMedia ??= ((query: string) => ({ matches: false, media: query, addEventListener: () => {}, removeEventListener: () => {} }) as unknown as MediaQueryList);
  });

  it('shows 10 people per page, filters by status and returns to page 1', () => {
    TestBed.configureTestingModule({
      imports: [UsersComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    const fixture = TestBed.createComponent(UsersComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.match((r) => r.url.endsWith('/catalog/regions')).forEach((req) => req.flush([]));
    const items = Array.from({ length: 13 }, (_, i) => staff(i + 1, i < 2 ? { status: 'Inactive' } : {}));
    http.expectOne((r) => r.url.endsWith('/users')).flush({ items, page: 1, pageSize: 500, totalItems: items.length, totalPages: 1 });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const range = () => el.querySelector('[data-testid="pager-range"]')?.textContent?.trim();
    expect(el.querySelectorAll('tbody tr.shk-row').length).toBe(10);
    expect(range()).toBe('1–10 de 13');

    el.querySelector<HTMLButtonElement>('button[aria-label="Página siguiente"]')!.click();
    fixture.detectChanges();
    expect(range()).toBe('11–13 de 13');

    Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim() === 'Inhabilitados')!.click();
    fixture.detectChanges();
    expect(range()).toBe('1–2 de 2');
    expect(el.querySelector('tbody')!.textContent).toContain('Inhabilitado');
  });
});
