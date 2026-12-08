import { Component, OnInit, computed, inject, input, output, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, of } from 'rxjs';
import { catchError, map, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { CreateSubjectRequestDto, StudyPlanDto, SubjectAdminItemDto, UpdateSubjectRequestDto } from '../../../api/schema';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { termUnit } from '../../../domain/grades';

export type SubjectFormMode =
  | { readonly kind: 'create'; readonly plan: StudyPlanDto; readonly diploma: boolean }
  | { readonly kind: 'edit'; readonly subject: SubjectAdminItemDto };

/** Alta / edición de una materia (ADR-021). El plan no cambia al editar: una materia de otro plan es otra materia. */
@Component({
  selector: 'shk-subject-form-dialog',
  imports: [FormsModule, ButtonComponent],
  templateUrl: './subject-form-dialog.component.html',
  styleUrl: './subject-form-dialog.component.css',
})
export class SubjectFormDialogComponent extends SubscriberComponent implements OnInit {
  readonly mode = input.required<SubjectFormMode>();
  readonly closed = output<void>();
  readonly saved = output<void>();

  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);

  protected readonly name = signal('');
  protected readonly code = signal('');
  protected readonly plan = signal<StudyPlanDto>('Quarterly');
  protected readonly termNumber = signal(1);
  protected readonly displayOrder = signal(1);
  protected readonly syllabusUrl = signal('');
  protected readonly saving = signal(false);
  protected readonly error = signal<string | null>(null);

  protected readonly isEdit = computed(() => this.mode().kind === 'edit');
  protected readonly isDiploma = computed(() => {
    const mode = this.mode();
    return mode.kind === 'create' ? mode.diploma : mode.subject.programType === 'Diploma';
  });
  protected readonly unit = computed(() => termUnit(this.plan()));

  ngOnInit(): void {
    const mode = this.mode();
    if (mode.kind === 'edit') {
      const s = mode.subject;
      this.name.set(s.name);
      this.code.set(s.code);
      this.plan.set(s.plan);
      this.termNumber.set(s.termNumber ?? 1);
      this.displayOrder.set(s.displayOrder);
      this.syllabusUrl.set(s.syllabusPdfUrl ?? '');
    } else {
      this.plan.set(mode.plan);
    }
  }

  protected submit(): void {
    this.error.set(null);
    const name = this.name().trim();
    const code = this.code().trim();
    const syllabus = this.syllabusUrl().trim();
    if (!name || !code) {
      this.error.set('Escribe el nombre y el código de la materia.');
      return;
    }

    if (syllabus && !/^https?:\/\//i.test(syllabus)) {
      this.error.set('El temario debe ser un enlace que empiece con http:// o https://.');
      return;
    }

    const mode = this.mode();
    const termNumber = this.isDiploma() ? null : this.termNumber();
    let save$: Observable<string>;
    if (mode.kind === 'edit') {
      const body: UpdateSubjectRequestDto = { code, name, termNumber, displayOrder: this.displayOrder() };
      save$ = this.api.put<void>(`/catalog/subjects/${mode.subject.id}`, body).pipe(map(() => mode.subject.id));
    } else {
      const body: CreateSubjectRequestDto = {
        code,
        name,
        programType: this.isDiploma() ? 'Diploma' : 'Quarterly',
        termNumber,
        displayOrder: this.displayOrder(),
        plan: this.isDiploma() ? 'Quarterly' : this.plan(),
      };
      save$ = this.api.post<string>('/catalog/subjects', body);
    }

    const previousSyllabus = mode.kind === 'edit' ? (mode.subject.syllabusPdfUrl ?? '') : '';
    this.saving.set(true);
    this.subs.sink = save$
      .pipe(
        switchMap((id) =>
          syllabus && syllabus !== previousSyllabus
            ? this.api.put<void>(`/catalog/subjects/${id}/syllabus`, { pdfUrl: syllabus })
            : of(null),
        ),
        tap({
          next: () => {
            this.toast.success(mode.kind === 'edit' ? 'Materia actualizada.' : 'Materia creada; los alumnos de ese periodo ya quedaron inscritos.');
            this.saved.emit();
          },
          error: (error) => this.error.set(error?.error?.detail ?? 'No se pudo guardar la materia.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.saving.set(false));
  }
}
