import { Component, computed, inject, input, signal } from '@angular/core';
import { DecimalPipe } from '@angular/common';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { combineLatest, of } from 'rxjs';
import { catchError, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { KardexResponseDto, KardexSubjectRowDto } from '../../../api/schema';
import { AuthStore } from '../../../core/auth/auth.store';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { BadgeComponent } from '../../../shared/ui/badge/badge.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';

const PASSING_GRADE = 7;

/**
 * Plan de control escolar, fase 8: vista del Kardex, reutilizada tanto por "Mi Kardex" (alumno,
 * studentId="me") como por el Kardex admin (Administrator/RegionalCoordinator/RegionalSecretary,
 * studentId=id real de un alumno de su alcance — el backend revalida el alcance en el handler,
 * RN-09). Descarga en PDF y envío por correo desde el día uno, confirmado por el usuario.
 *
 * Rediseño del flujo de asignación (2026-10): "en el detalle de cada alumno debería poderse
 * asignar sus calificaciones por semestre o cuatrimestre" — antes, corregir la calificación de una
 * materia de un alumno concreto obligaba a ir a Calificaciones y buscar el grupo correspondiente.
 * El input `editable` (prendido solo por KardexAdminComponent, nunca por "Mi Kardex" del alumno)
 * agrega captura en línea por materia, directamente aquí en el detalle del alumno — reutiliza
 * RecordGradeCommand (mismo endpoint que ya usa Calificaciones), así que las reglas de negocio
 * (mínimo 7, solo Teacher dueño o Administrator) se validan igual en el backend. Solo se habilita
 * de verdad para Administrator (RecordGradeCommand no acepta Coordinador/Secretario regional).
 */
@Component({
  selector: 'shk-kardex-view',
  imports: [CardComponent, ButtonComponent, BadgeComponent, DecimalPipe, FormsModule],
  templateUrl: './kardex-view.component.html',
  styleUrl: './kardex-view.component.css',
})
export class KardexViewComponent {
  readonly studentId = input.required<string>();

  /** Solo KardexAdminComponent lo enciende (nunca "Mi Kardex" del alumno). Aun encendido, la
   * captura real solo se habilita si el rol es Administrator (ver canEdit) — RecordGradeCommand
   * no acepta RegionalCoordinator/RegionalSecretary. */
  readonly editable = input(false);

  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly auth = inject(AuthStore);

  protected readonly downloading = signal(false);
  protected readonly sending = signal(false);
  protected readonly overrideEmail = signal('');
  protected readonly savingOfferingId = signal<string | null>(null);
  protected readonly draftGrades = signal<Record<string, number | null>>({});
  private readonly refreshTick = signal(0);

  protected readonly isStaff = () => this.auth.role() !== 'Student';
  protected readonly canEdit = computed(() => this.editable() && this.auth.role() === 'Administrator');

  protected readonly kardex = toSignal(
    combineLatest([toObservable(this.studentId), toObservable(this.refreshTick)]).pipe(
      switchMap(([id]) =>
        this.api.get<KardexResponseDto>(`/kardex/${id}`).pipe(
          tap((data) => {
            const drafts: Record<string, number | null> = {};
            for (const row of data.subjects) {
              if (row.offeringId) drafts[row.offeringId] = row.grade;
            }
            this.draftGrades.set(drafts);
          }),
          catchError(() => of<KardexResponseDto | null>(null)),
        ),
      ),
    ),
    { initialValue: null as KardexResponseDto | null },
  );

  protected onDraftChange(offeringId: string, value: number | null): void {
    this.draftGrades.update((drafts) => ({ ...drafts, [offeringId]: value }));
  }

  protected isDirty(row: KardexSubjectRowDto): boolean {
    if (!row.offeringId) return false;
    const draft = this.draftGrades()[row.offeringId];
    return (draft ?? null) !== (row.grade ?? null);
  }

  protected saveGrade(row: KardexSubjectRowDto): void {
    const offeringId = row.offeringId;
    const draft = offeringId ? this.draftGrades()[offeringId] : null;
    if (!offeringId || draft === null || draft === undefined || Number.isNaN(draft)) return;

    this.savingOfferingId.set(offeringId);
    this.api.put<void>(`/academic/offerings/${offeringId}/enrollments/${this.studentId()}/grade`, { grade: Math.round(draft) }).pipe(
      tap({
        next: () => {
          this.toast.success(`Calificación de "${row.subjectName}" guardada.`);
          this.refreshTick.update((n) => n + 1);
        },
        error: (error) => this.toast.error(error?.error?.detail ?? `No se pudo guardar la calificación de "${row.subjectName}".`),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.savingOfferingId.set(null));
  }

  protected downloadPdf(): void {
    this.downloading.set(true);
    this.api.getBlob(`/kardex/${this.studentId()}/pdf`).pipe(
      tap({
        next: (blob) => {
          const url = URL.createObjectURL(blob);
          const link = document.createElement('a');
          link.href = url;
          link.download = `Kardex-${this.kardex()?.enrollmentNumber ?? this.studentId()}.pdf`;
          link.click();
          URL.revokeObjectURL(url);
        },
        error: () => this.toast.error('No se pudo generar el PDF del Kardex.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.downloading.set(false));
  }

  protected sendEmail(): void {
    this.sending.set(true);
    const email = this.overrideEmail().trim();

    this.api.post(`/kardex/${this.studentId()}/email`, { email: email || null }).pipe(
      tap({
        next: () => this.toast.success('Kardex enviado por correo.'),
        error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo enviar el Kardex por correo.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.sending.set(false));
  }
}
