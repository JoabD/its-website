import { DOCUMENT } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { RecaptchaService } from '../../../core/security/recaptcha.service';
import { RegionListItemDto, SubmitApplicationRequestDto, SubmitApplicationResponseDto } from '../../../api/schema';
import { DIPLOMA_PROGRAMS, Modality } from '../../../domain/models';
import { FULL_NAME_MESSAGES, normalizeFullName } from '../../../domain/person-name';
import { fullNameValidator } from '../../../shared/forms/full-name.validator';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { PUBLIC_MOBILE_QUERY, mediaQuery } from '../../../shared/layout/media-query';

const RECAPTCHA_ACTION = 'submit_application';

export type AdmissionStep = 1 | 2 | 3;

interface ModalityOption {
  readonly value: Modality;
  readonly label: string;
  readonly hint: string;
  readonly icon: string;
}

/**
 * Public admission form (ADR-036). Same reactive form, validation, reCAPTCHA v3 and request as
 * before. Desktop shows the three numbered sections at once (the optional one collapsed); phones show
 * one step at a time with a progress bar, finished steps collapsed into summary rows and a sticky
 * "Atrás / Continuar" bar. Each step is validated before moving on.
 */
@Component({
  selector: 'shk-admission-form',
  imports: [ReactiveFormsModule],
  templateUrl: './admission-form.component.html',
  styleUrl: './admission-form.component.css',
})
export class AdmissionFormComponent extends SubscriberComponent {
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly api = inject(ApiClient);
  private readonly recaptcha = inject(RecaptchaService);
  private readonly document = inject(DOCUMENT);

  protected readonly isMobile = mediaQuery(PUBLIC_MOBILE_QUERY);

  protected readonly submitting = signal(false);
  protected readonly sent = signal(false);
  protected readonly error = signal('');
  protected readonly folio = signal('');

  /** Current step of the phone wizard (desktop ignores it and shows every section). */
  protected readonly step = signal<AdmissionStep>(1);
  /** Desktop: the optional section starts collapsed. */
  protected readonly optionalOpen = signal(false);

  protected readonly documentsUrl = 'https://drive.google.com/drive/folders/1dn26yWvpntK7KClQ2C1GSYvKVd5ofpHv?usp=sharing';

  protected readonly modalityOptions: readonly ModalityOption[] = [
    { value: 'Onsite', label: 'Presencial', hint: 'Clases en una sede regional', icon: 'bi-building' },
    { value: 'Online', label: 'En línea', hint: 'Estudia desde donde estés', icon: 'bi-laptop' },
    { value: 'Diploma', label: 'Diplomado', hint: '20 semanas de especialización', icon: 'bi-mortarboard' },
  ];

  private readonly regions = toSignal(
    this.api
      .get<RegionListItemDto[]>('/catalog/regions')
      .pipe(catchError(() => of<RegionListItemDto[]>([]))),
    { initialValue: [] as RegionListItemDto[] },
  );
  protected readonly diplomaPrograms = DIPLOMA_PROGRAMS;

  protected readonly onsiteRegions = computed(() =>
    this.regions().filter((region) => region.modalityScope.includes('Onsite')),
  );

  protected readonly form = this.fb.group({
    // RN-35 (ADR-043): name and surname, no abbreviations.
    fullName: this.fb.control('', fullNameValidator),
    email: this.fb.control('', [Validators.required, Validators.email]),
    phone: this.fb.control('', Validators.required),
    modality: this.fb.control<Modality>('Onsite'),
    requestedRegionId: this.fb.control(''),
    // Default to the first (today, the only) diploma program so Diploma applicants don't have to pick it.
    diplomaProgram: this.fb.control(DIPLOMA_PROGRAMS[0] ?? ''),
    churchName: this.fb.control(''),
    area: this.fb.control(''),
    community: this.fb.control(''),
    municipality: this.fb.control(''),
    state: this.fb.control(''),
    studyPurpose: this.fb.control(''),
  });

  /** Form value as a signal, for the radio cards and the phone summary rows. */
  private readonly value = toSignal(this.form.valueChanges, { initialValue: this.form.getRawValue() });

  protected readonly modality = computed(() => this.value().modality ?? 'Onsite');

  protected readonly contactSummary = computed(() =>
    [this.value().fullName, this.value().email].filter((part) => !!part?.trim()).join(' · '),
  );

  protected readonly modalitySummary = computed(() => {
    const value = this.value();
    const label = this.modalityOptions.find((option) => option.value === value.modality)?.label ?? '';
    if (value.modality === 'Onsite') {
      const region = this.onsiteRegions().find((r) => r.id === value.requestedRegionId)?.name;
      return region ? `${label} · ${region}` : label;
    }
    if (value.modality === 'Diploma' && value.diplomaProgram) return `${label} · ${value.diplomaProgram}`;
    return label;
  });

  protected readonly progressPercent = computed(() => Math.round((this.step() / 3) * 100));

  /** Spanish message for the full-name field: required, invalid characters or missing surname. */
  protected fullNameError(): string {
    const errors = this.form.controls.fullName.errors;
    if (errors?.['fullNameInvalidCharacters']) return FULL_NAME_MESSAGES.invalidCharacters;
    if (errors?.['fullNameIncomplete']) return FULL_NAME_MESSAGES.incomplete;
    return FULL_NAME_MESSAGES.required;
  }

  protected invalid(control: 'fullName' | 'email' | 'phone'): boolean {
    const field = this.form.controls[control];
    return field.invalid && (field.touched || field.dirty);
  }

  protected showRegionError(): boolean {
    const control = this.form.controls.requestedRegionId;
    return this.form.controls.modality.value === 'Onsite' && control.touched && !control.value;
  }

  protected showDiplomaError(): boolean {
    const control = this.form.controls.diplomaProgram;
    return this.form.controls.modality.value === 'Diploma' && control.touched && !control.value;
  }

  /** Validates one step, marking its fields as touched so their errors show. */
  protected isStepValid(step: AdmissionStep): boolean {
    const controls = this.form.controls;
    if (step === 1) {
      controls.fullName.markAsTouched();
      controls.email.markAsTouched();
      controls.phone.markAsTouched();
      return controls.fullName.valid && controls.email.valid && controls.phone.valid;
    }
    if (step === 2) {
      const modality = controls.modality.value;
      if (modality === 'Onsite' && !controls.requestedRegionId.value) {
        controls.requestedRegionId.markAsTouched();
        return false;
      }
      if (modality === 'Diploma' && !controls.diplomaProgram.value) {
        controls.diplomaProgram.markAsTouched();
        return false;
      }
    }
    return true;
  }

  protected nextStep(): void {
    const current = this.step();
    if (current === 3 || !this.isStepValid(current)) return;
    this.goToStep((current + 1) as AdmissionStep);
  }

  protected previousStep(): void {
    const current = this.step();
    if (current > 1) this.goToStep((current - 1) as AdmissionStep);
  }

  /** Phone "Editar" on a finished step. */
  protected goToStep(step: AdmissionStep): void {
    this.step.set(step);
    if (this.isMobile()) {
      requestAnimationFrame(() => this.scrollTo('solicitud'));
    }
  }

  protected toggleOptional(): void {
    this.optionalOpen.update((open) => !open);
  }

  /** Desktop aside links. */
  protected goToSection(id: string): void {
    if (id === 'para-conocerte') this.optionalOpen.set(true);
    requestAnimationFrame(() => this.scrollTo(id));
  }

  private scrollTo(id: string): void {
    this.document.getElementById(id)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected async submit(): Promise<void> {
    if (this.submitting()) return;

    // Phones: Enter on a field of steps 1–2 moves to the next step instead of sending.
    if (this.isMobile() && this.step() < 3) {
      this.nextStep();
      return;
    }

    if (!this.isStepValid(1)) {
      this.step.set(1);
      return;
    }
    if (!this.isStepValid(2)) {
      this.step.set(2);
      return;
    }

    const value = this.form.getRawValue();

    this.submitting.set(true);
    this.error.set('');

    try {
      const recaptchaToken = await this.recaptcha.execute(RECAPTCHA_ACTION);
      const request: SubmitApplicationRequestDto = {
        ...value,
        fullName: normalizeFullName(value.fullName),
        requestedRegionId: value.modality === 'Onsite' ? value.requestedRegionId : null,
        diplomaProgram: value.modality === 'Diploma' ? value.diplomaProgram : null,
        onlineReason: null,
        recaptchaToken,
      };

      this.subs.sink = this.api
        .post<SubmitApplicationResponseDto>('/admissions/applications', request)
        .subscribe({
          next: (response) => {
            this.folio.set(response.folio);
            this.sent.set(true);
            this.submitting.set(false);
          },
          error: (err: unknown) => {
            this.submitting.set(false);
            this.error.set(
              (err as { error?: { detail?: string } })?.error?.detail ??
                'No se pudo enviar tu solicitud. Intenta de nuevo.',
            );
          },
        });
    } catch {
      this.submitting.set(false);
      this.error.set(
        'No pudimos verificar que no eres un robot. Revisa tu conexión e intenta de nuevo.',
      );
    }
  }
}
