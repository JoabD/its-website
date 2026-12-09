import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AdmissionsComponent } from './admissions.component';

describe('AdmissionsComponent (ADR-034)', () => {
  beforeAll(() => {
    window.matchMedia ??= ((query: string) => ({ matches: false, media: query, addEventListener: () => {}, removeEventListener: () => {} }) as unknown as MediaQueryList);
  });

  it('asks the server for 10 applications per page and requests the next page', async () => {
    TestBed.configureTestingModule({
      imports: [AdmissionsComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting(), provideRouter([])],
    });
    const fixture = TestBed.createComponent(AdmissionsComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    await new Promise((resolve) => setTimeout(resolve, 400)); // la búsqueda tiene debounce de 350 ms

    const first = http.expectOne((r) => r.url.endsWith('/admissions/applications'));
    expect(first.request.params.get('pageSize')).toBe('10');
    expect(first.request.params.get('page')).toBe('1');
    expect(first.request.params.get('status')).toBe('Pending');
    const items = Array.from({ length: 10 }, (_, i) => ({
      id: `a${i}`,
      folio: `SOL-${i}`,
      applicantName: `Solicitante ${i}`,
      modality: 'Online',
      regionName: 'Región Virtual',
      status: 'Pending',
      submittedAtUtc: '2026-12-01T00:00:00Z',
      purgeScheduledAtUtc: null,
    }));
    first.flush({ items, page: 1, pageSize: 10, totalItems: 23, totalPages: 3 });
    fixture.detectChanges();

    const el = fixture.nativeElement as HTMLElement;
    expect(el.querySelectorAll('tbody tr.shk-row').length).toBe(10);
    expect(el.querySelector('[data-testid="pager-range"]')?.textContent?.trim()).toBe('1–10 de 23');

    el.querySelector<HTMLButtonElement>('button[aria-label="Página siguiente"]')!.click();
    fixture.detectChanges();
    const second = http.expectOne((r) => r.url.endsWith('/admissions/applications'));
    expect(second.request.params.get('page')).toBe('2');
  });
});
