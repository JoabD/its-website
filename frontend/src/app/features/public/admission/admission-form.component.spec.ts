import { provideZonelessChangeDetection } from '@angular/core';
import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { AdmissionFormComponent } from './admission-form.component';

/** Exposes the protected step API for the test. */
type StepApi = {
  step: () => number;
  nextStep: () => void;
  previousStep: () => void;
  form: AdmissionFormComponent['form'];
};

describe('AdmissionFormComponent steps (ADR-036)', () => {
  function setup() {
    TestBed.configureTestingModule({
      imports: [AdmissionFormComponent],
      providers: [provideZonelessChangeDetection(), provideRouter([]), provideHttpClient(), provideHttpClientTesting()],
    });
    const fixture = TestBed.createComponent(AdmissionFormComponent);
    fixture.detectChanges();
    TestBed.inject(HttpTestingController)
      .expectOne((r) => r.url.endsWith('/catalog/regions'))
      .flush([{ id: 'r1', name: 'Norte', modalityScope: ['Onsite'] }]);
    return { fixture, api: fixture.componentInstance as unknown as StepApi };
  }

  it('does not leave step 1 until the contact fields are valid', () => {
    const { api } = setup();
    api.nextStep();
    expect(api.step()).toBe(1);
    expect(api.form.controls.fullName.touched).toBe(true);

    api.form.patchValue({ fullName: 'Ana Pérez', email: 'ana@example.com', phone: '5512345678' });
    api.nextStep();
    expect(api.step()).toBe(2);
  });

  it('RN-35: does not leave step 1 with a name without surname', () => {
    const { api } = setup();
    api.form.patchValue({ fullName: 'Dul', email: 'dul@example.com', phone: '5512345678' });
    api.nextStep();
    expect(api.step()).toBe(1);
    expect(api.form.controls.fullName.errors).toEqual({ fullNameIncomplete: true });

    api.form.patchValue({ fullName: 'Dulce Doe' });
    api.nextStep();
    expect(api.step()).toBe(2);
  });

  it('requires a region for Presencial before step 3, and can go back', () => {
    const { api } = setup();
    api.form.patchValue({ fullName: 'Ana Pérez', email: 'ana@example.com', phone: '5512345678' });
    api.nextStep();

    api.nextStep();
    expect(api.step()).toBe(2);
    expect(api.form.controls.requestedRegionId.touched).toBe(true);

    api.form.patchValue({ requestedRegionId: 'r1' });
    api.nextStep();
    expect(api.step()).toBe(3);

    api.previousStep();
    expect(api.step()).toBe(2);
  });

  it('En línea needs no region', () => {
    const { api } = setup();
    api.form.patchValue({ fullName: 'Ana Pérez', email: 'ana@example.com', phone: '5512345678', modality: 'Online' });
    api.nextStep();
    api.nextStep();
    expect(api.step()).toBe(3);
  });
});
