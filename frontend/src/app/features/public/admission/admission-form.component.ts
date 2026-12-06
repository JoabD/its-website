import { Component, computed, inject, signal } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { RecaptchaService } from '../../../core/security/recaptcha.service';
import { RegionListItemDto, SubmitApplicationRequestDto, SubmitApplicationResponseDto } from '../../../api/schema';
import { DIPLOMA_PROGRAMS, Modality } from '../../../domain/models';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';

const RECAPTCHA_ACTION = 'submit_application';

@Component({
  selector: 'shk-admission-form',
  imports: [ReactiveFormsModule, ButtonComponent],
  templateUrl: './admission-form.component.html',
  styleUrl: './admission-form.component.css',
})
export class AdmissionFormComponent extends SubscriberComponent {
  private readonly fb = inject(NonNullableFormBuilder);
  private readonly api = inject(ApiClient);
  private readonly recaptcha = inject(RecaptchaService);

  protected readonly submitting = signal(false);
  protected readonly sent = signal(false);
  protected readonly error = signal('');
  protected readonly folio = signal('');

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
    fullName: this.fb.control('', Validators.required),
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

  protected async submit(): Promise<void> {
    if (this.submitting()) return;
    if (this.form.invalid) {
      this.form.markAllAsTouched();
      return;
    }

    const value = this.form.getRawValue();
    if (value.modality === 'Onsite' && !value.requestedRegionId) {
      this.form.controls.requestedRegionId.markAsTouched();
      return;
    }
    if (value.modality === 'Diploma' && !value.diplomaProgram) {
      this.form.controls.diplomaProgram.markAsTouched();
      return;
    }

    this.submitting.set(true);
    this.error.set('');

    try {
      const recaptchaToken = await this.recaptcha.execute(RECAPTCHA_ACTION);
      const request: SubmitApplicationRequestDto = {
        ...value,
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
