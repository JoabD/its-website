import { registerLocaleData } from '@angular/common';
import localeEsMx from '@angular/common/locales/es-MX';
import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { ActivatedRoute, convertToParamMap, provideRouter } from '@angular/router';
import { of } from 'rxjs';
import { VerifyDocumentComponent } from './verify-document.component';

registerLocaleData(localeEsMx, 'es-MX');

describe('VerifyDocumentComponent', () => {
  function setup(folio: string) {
    TestBed.configureTestingModule({
      imports: [VerifyDocumentComponent],
      providers: [
        provideZonelessChangeDetection(),
        provideRouter([]),
        provideHttpClient(),
        provideHttpClientTesting(),
        { provide: ActivatedRoute, useValue: { paramMap: of(convertToParamMap({ folio })) } },
      ],
    });
    const fixture = TestBed.createComponent(VerifyDocumentComponent);
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    return { fixture, http };
  }

  it('shows the document when the folio exists', async () => {
    const { fixture, http } = setup('BOL-2026-ABC123');
    http.expectOne((r) => r.url.endsWith('/public/documents/verify/BOL-2026-ABC123')).flush({
      folio: 'BOL-2026-ABC123',
      documentType: 'Boleta de calificaciones',
      studentName: 'Ana Pérez',
      description: 'Primer cuatrimestre — 2026-1',
      issuedAtUtc: '2026-11-30T18:00:00Z',
      isValid: true,
      revision: 1,
      note: null,
      matricula: 'ITS/VI/00005',
    });
    await fixture.whenStable();
    fixture.detectChanges();

    const text = (fixture.nativeElement as HTMLElement).textContent ?? '';
    expect(text).toContain('Documento auténtico');
    expect(text).toContain('Ana Pérez');
    // ADR-030: se muestra la matrícula, no el código del documento (que no se rotula como «Folio»).
    expect(text).toContain('ITS/VI/00005');
    expect(text).not.toContain('Folio');
    expect(text).not.toContain('BOL-2026-ABC123');
    http.verify();
  });

  it('asks for the code without calling the API when there is no folio (ADR-036)', async () => {
    const { fixture, http } = setup('');
    await fixture.whenStable();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Código del documento');
    http.expectNone((r) => r.url.includes('/public/documents/verify'));
    http.verify();
  });

  it('shows "not found" when the API answers 404', async () => {
    const { fixture, http } = setup('NOPE-000000');
    http
      .expectOne((r) => r.url.endsWith('/public/documents/verify/NOPE-000000'))
      .flush({ detail: 'No existe' }, { status: 404, statusText: 'Not Found' });
    await fixture.whenStable();
    fixture.detectChanges();

    expect((fixture.nativeElement as HTMLElement).textContent).toContain('Documento no encontrado');
    http.verify();
  });
});
