import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { StudentPaymentRowDto } from '../../../api/schema';
import { PaymentsComponent } from './payments.component';

function row(i: number, monthsDue: string[]): StudentPaymentRowDto {
  return {
    studentId: `s${i}`,
    enrollmentNumber: 100 + i,
    studentName: `Alumno ${String(i).padStart(2, '0')}`,
    regionName: 'Región Virtual',
    email: '',
    phone: '',
    paidByMonth: {},
    monthsDue,
  };
}

describe('PaymentsComponent (ADR-034)', () => {
  beforeAll(() => {
    window.matchMedia ??= ((query: string) => ({ matches: false, media: query, addEventListener: () => {}, removeEventListener: () => {} }) as unknown as MediaQueryList);
  });

  it('shows 10 students per page and filters by balance', () => {
    TestBed.configureTestingModule({
      imports: [PaymentsComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    const fixture = TestBed.createComponent(PaymentsComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne((r) => r.url.endsWith('/catalog/regions')).flush([]);
    http.expectOne((r) => r.url.endsWith('/academic/periods/current')).flush({ id: 'p1', monthCodes: ['202609'], allMonthCodes: ['202609'] });
    fixture.detectChanges();

    const items = Array.from({ length: 14 }, (_, i) => row(i + 1, i < 3 ? ['202609'] : []));
    http.match((r) => r.url.endsWith('/payments/matrix')).forEach((req) => req.flush({ items, page: 1, pageSize: 500, totalItems: 14, totalPages: 1, months: [] }));
    http.match((r) => r.url.endsWith('/payments/summary')).forEach((req) => req.flush(null));
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    const range = () => el.querySelector('[data-testid="pager-range"]')?.textContent?.trim();
    expect(el.querySelectorAll('tbody tr.shk-row').length).toBe(10);
    expect(range()).toBe('1–10 de 14');

    Array.from(el.querySelectorAll<HTMLButtonElement>('button')).find((b) => b.textContent?.trim() === 'Con adeudo')!.click();
    fixture.detectChanges();
    expect(range()).toBe('1–3 de 3');
    expect(el.querySelector('tbody')!.textContent).toContain('1 mes pendiente');
  });
});
