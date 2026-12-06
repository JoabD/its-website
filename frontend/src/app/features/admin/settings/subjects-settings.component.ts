import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { of } from 'rxjs';
import { catchError, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { CreateSubjectRequestDto, CurriculumSubjectDto, ProgramTypeDto, StudyPlanDto } from '../../../api/schema';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { BadgeComponent } from '../../../shared/ui/badge/badge.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { PROGRAM_TYPE_LABELS, STUDY_PLAN_LABELS } from '../../../domain/models';

/**
 * "Catálogo de materias" (2026-10, pedido explícito del cliente: "necesito que hagamos un
 * mecanismo... el admin debe también de tener la posibilidad de poder agregar una materia nueva al
 * plan que sea y del número de cuatrimestre o semestre que sea"). Da de alta QUÉ materias existen
 * — a propósito es una pantalla distinta de **Materias** (`academic.component.ts`), que decide
 * quién la da y en qué región (una "oferta"), no qué materias hay. Se repite ese deslinde en el
 * texto de ambas pantallas para no repetir la confusión de nombres que ya se corrigió una vez ahí
 * ("esto es demasiado confuso para un usuario").
 *
 * Corrige también un hueco real del backend: `CreateSubjectCommand` ya existía, pero nunca recibía
 * el plan de estudios — así que SIEMPRE creaba la materia como Cuatrimestral, sin ninguna forma de
 * dar de alta una materia Semestral. Esta pantalla es la primera en mandar ese campo.
 */
@Component({
  selector: 'shk-subjects-settings',
  imports: [CardComponent, BadgeComponent, ButtonComponent, FormsModule],
  templateUrl: './subjects-settings.component.html',
  styleUrl: './subjects-settings.component.css',
})
export class SubjectsSettingsComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly refreshTick = signal(0);

  protected readonly searchText = signal('');
  protected readonly createOpen = signal(false);
  protected readonly creating = signal(false);
  protected readonly removingId = signal<string | null>(null);
  protected readonly error = signal<string | null>(null);

  protected readonly name = signal('');
  protected readonly code = signal('');
  protected readonly programType = signal<ProgramTypeDto>('Quarterly');
  protected readonly plan = signal<StudyPlanDto>('Quarterly');
  protected readonly termNumber = signal(1);
  protected readonly displayOrder = signal(1);

  protected readonly subjects = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() => this.api.get<CurriculumSubjectDto[]>('/catalog/subjects').pipe(catchError(() => of<CurriculumSubjectDto[]>([])))),
    ),
    { initialValue: [] as CurriculumSubjectDto[] },
  );

  protected readonly filteredSubjects = computed(() => {
    const search = this.searchText().trim().toLowerCase();
    const all = [...this.subjects()].sort(
      (a, b) => a.plan.localeCompare(b.plan) || (a.termNumber ?? 0) - (b.termNumber ?? 0) || a.name.localeCompare(b.name),
    );
    return search ? all.filter((s) => s.name.toLowerCase().includes(search) || s.code.toLowerCase().includes(search)) : all;
  });

  protected readonly emptyMessage = computed(() =>
    this.searchText().trim() ? 'Ninguna materia coincide con tu búsqueda.' : 'Todavía no hay materias en el catálogo.',
  );

  protected planLabel(plan: StudyPlanDto): string {
    return STUDY_PLAN_LABELS[plan];
  }

  protected programTypeLabel(programType: CurriculumSubjectDto['programType']): string {
    return PROGRAM_TYPE_LABELS[programType as 'Quarterly' | 'Diploma'];
  }

  protected termLabel(subject: CurriculumSubjectDto): string {
    if (subject.termNumber === null) return 'Diplomado';
    return subject.plan === 'Semester' ? `Semestre ${subject.termNumber}` : `Cuatrimestre ${subject.termNumber}`;
  }

  protected openCreate(): void {
    this.name.set('');
    this.code.set('');
    this.programType.set('Quarterly');
    this.plan.set('Quarterly');
    this.termNumber.set(1);
    this.displayOrder.set(1);
    this.error.set(null);
    this.createOpen.set(true);
  }

  protected submitCreate(): void {
    this.error.set(null);

    if (!this.name().trim() || !this.code().trim()) {
      this.error.set('Completa el nombre y el código de la materia.');
      return;
    }

    const body: CreateSubjectRequestDto = {
      code: this.code().trim(),
      name: this.name().trim(),
      programType: this.programType(),
      termNumber: this.programType() === 'Diploma' ? null : this.termNumber(),
      displayOrder: this.displayOrder(),
      plan: this.programType() === 'Diploma' ? 'Quarterly' : this.plan(),
    };

    this.creating.set(true);
    this.api
      .post<string>('/catalog/subjects', body)
      .pipe(
        tap({
          next: () => {
            this.toast.success('Materia agregada al catálogo.');
            this.createOpen.set(false);
            this.refreshTick.update((n) => n + 1);
          },
          error: (error) => this.error.set(error?.error?.detail ?? 'No se pudo agregar la materia.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.creating.set(false));
  }

  protected removeSubject(subject: CurriculumSubjectDto): void {
    if (this.removingId() !== null) return;
    if (!confirm(`¿Quitar "${subject.name}" del catálogo? Esto no afecta a las materias ya asignadas a profesores, pero no podrás volver a asignarla.`)) return;

    this.removingId.set(subject.id);
    this.api
      .delete<void>(`/catalog/subjects/${subject.id}`)
      .pipe(
        tap({
          next: () => {
            this.toast.success('Materia quitada del catálogo.');
            this.refreshTick.update((n) => n + 1);
          },
          error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo quitar la materia.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.removingId.set(null));
  }
}
