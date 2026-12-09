import { Component, inject, input, output, signal } from '@angular/core';
import { Observable, concat, of } from 'rxjs';
import { catchError, last, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';

export type DeleteStudentOutcome = 'deactivated' | 'deleted';

/** Lo mínimo para identificar al alumno (lo cumplen GradeMatrixRowDto y los renglones de Alumnos). */
export interface DeletableStudent {
  readonly studentId: string;
  readonly fullName: string;
  readonly matricula: string | null;
  readonly enrollmentNumber: number;
  /** Desde Alumnos (ADR-034): si ya está de baja, solo queda eliminarlo definitivamente. */
  readonly alreadyInactive?: boolean;
}

/**
 * «Eliminar alumno» desde Calificaciones (ADR-027). El backend exige dos pasos
 * (DeleteStudentCommandHandler: solo se elimina a un alumno ya dado de baja) y la matriz solo
 * muestra alumnos activos, así que este diálogo los hace explícitos en vez de saltárselos:
 * por defecto solo «Dar de baja» (reversible desde Alumnos → Reactivar; el alumno sale de la
 * matriz). Eliminar definitivamente requiere marcar la casilla «no se puede deshacer», y entonces
 * se ejecutan los dos comandos existentes en orden: baja y luego borrado.
 */
@Component({
  selector: 'shk-delete-student-dialog',
  imports: [ButtonComponent],
  templateUrl: './delete-student-dialog.component.html',
  styleUrl: './delete-student-dialog.component.css',
})
export class DeleteStudentDialogComponent extends SubscriberComponent {
  readonly student = input.required<DeletableStudent>();
  readonly closed = output<void>();
  readonly done = output<DeleteStudentOutcome>();

  private readonly api = inject(ApiClient);

  protected readonly deletePermanently = signal(false);
  protected readonly working = signal(false);
  protected readonly error = signal<string | null>(null);

  protected close(): void {
    if (!this.working()) this.closed.emit();
  }

  protected confirm(): void {
    if (this.working()) return;
    const id = this.student().studentId;
    const inactive = this.student().alreadyInactive === true;
    const permanent = inactive || this.deletePermanently();
    if (inactive && !this.deletePermanently()) return;
    const steps: Observable<unknown>[] = inactive ? [] : [this.api.post<void>(`/students/${id}/status`, { active: false })];
    if (permanent) steps.push(this.api.delete<void>(`/students/${id}`));

    this.error.set(null);
    this.working.set(true);
    this.subs.sink = concat(...steps)
      .pipe(
        last(undefined, null),
        tap({
          next: () => this.done.emit(permanent ? 'deleted' : 'deactivated'),
          error: (error) => this.error.set(error?.error?.detail ?? 'No se pudo completar la operación.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.working.set(false));
  }
}
