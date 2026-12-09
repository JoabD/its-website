import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { HistoricalCaptureOptionsDto } from '../../../api/schema';
import { HistoricalCaptureDialogComponent } from './historical-capture-dialog.component';

const OPTIONS: HistoricalCaptureOptionsDto = {
  studentId: 'st1',
  fullName: 'Ana Pérez',
  plan: 'Semester',
  currentTermLabel: 'Tercer semestre',
  terms: [
    {
      term: 1,
      termLabel: 'Primer semestre',
      subjects: [
        { id: 's1', name: 'Pentateuco', displayOrder: 1 },
        { id: 's2', name: 'Hermenéutica', displayOrder: 2 },
        { id: 's3', name: 'Griego', displayOrder: 3 },
      ],
    },
    { term: 2, termLabel: 'Segundo semestre', subjects: [{ id: 's4', name: 'Homilética', displayOrder: 1 }] },
  ],
};

describe('HistoricalCaptureDialogComponent (RN-33)', () => {
  async function setup() {
    TestBed.configureTestingModule({
      imports: [HistoricalCaptureDialogComponent],
      providers: [provideZonelessChangeDetection(), provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(HistoricalCaptureDialogComponent);
    fixture.componentRef.setInput('studentId', 'st1');
    const http = TestBed.inject(HttpTestingController);
    fixture.detectChanges();
    http.expectOne((r) => r.url.endsWith('/kardex/st1/historical-capture') && r.method === 'GET').flush(OPTIONS);
    await fixture.whenStable();
    fixture.detectChanges();
    const el = fixture.nativeElement as HTMLElement;
    const type = async (input: Element, value: string) => {
      (input as HTMLInputElement).value = value;
      input.dispatchEvent(new Event('input'));
      await fixture.whenStable();
      fixture.detectChanges();
    };
    return { fixture, http, el, type };
  }

  it('previews floor-7, not-presented and the truncated average before saving', async () => {
    const { el, type, http } = await setup();
    const grades = el.querySelectorAll('input.grade');
    expect(grades.length).toBe(3);

    await type(grades[0]!, '9.4');
    await type(grades[1]!, '5');
    // s3 vacía ⇒ 7.0 no presentó

    const text = el.textContent ?? '';
    expect(text).toContain('Se registrará 7.0 (capturada 5.0)');
    expect(text).toContain('Se registrará 7.0 · no presentó');
    const summary = el.querySelector('.summary')!.textContent ?? '';
    expect(summary).toContain('7.8'); // (9.4 + 7 + 7) / 3 = 7.8
    http.verify();
  });

  it('requires the period label and the acknowledgement, then posts captured values (empty ⇒ null)', async () => {
    const { el, type, http, fixture } = await setup();
    const save = () => Array.from(el.querySelectorAll('button')).find((b) => b.textContent?.includes('Congelar boleta'))!;
    await type(el.querySelectorAll('input.grade')[1]!, '5');
    expect(save().disabled).toBe(true);

    await type(el.querySelector('input[placeholder="Enero–Abril 2025"]')!, 'Enero–Junio 2025');
    const ack = el.querySelector('.ack input') as HTMLInputElement;
    ack.checked = true;
    ack.dispatchEvent(new Event('change'));
    await fixture.whenStable();
    fixture.detectChanges();
    expect(save().disabled).toBe(false);

    save().click();
    const request = http.expectOne((r) => r.url.endsWith('/kardex/st1/historical-capture') && r.method === 'POST');
    expect(request.request.body).toEqual({
      term: 1,
      periodLabel: 'Enero–Junio 2025',
      grades: [
        { subjectId: 's1', grade: null },
        { subjectId: 's2', grade: 5 },
        { subjectId: 's3', grade: null },
      ],
    });
    request.flush({
      reportCardId: 'c1', folio: 'ITS-B-2612-ABC234', term: 1, termLabel: 'Primer semestre', periodName: 'Enero–Junio 2025',
      average: 7, notPresentedCount: 2, adjustedCount: 1,
    });
    await fixture.whenStable();
    fixture.detectChanges();
    expect(el.textContent).toContain('ITS-B-2612-ABC234');
    http.verify();
  });
});
