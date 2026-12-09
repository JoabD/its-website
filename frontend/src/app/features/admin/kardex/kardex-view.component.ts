import { Component, computed, inject, input, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { combineLatest, of } from 'rxjs';
import { catchError, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { KardexResponseDto, KardexSubjectRowDto, KardexTermGroupDto, ReportCardCorrectionRequestDto } from '../../../api/schema';
import { AuthStore } from '../../../core/auth/auth.store';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { BadgeComponent, BadgeTone } from '../../../shared/ui/badge/badge.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { MODALITY_LABELS, STUDY_PLAN_LABELS } from '../../../domain/models';
import { formatGrade, parseGradeInput, termLabel } from '../../../domain/grades';
import { AcademicDocumentsComponent } from './academic-documents.component';
import { HistoricalCaptureDialogComponent } from './historical-capture-dialog.component';

interface CorrectionDraft {
  readonly reportCardId: string;
  readonly subjectId: string;
  readonly subjectName: string;
  readonly grade: string;
  readonly reason: string;
}

/**
 * Vista del Kardex (ADR-021), reutilizada por "Mi Kardex" (studentId="me") y por el Kardex admin.
 * Ya no hay aprobada/reprobada (RN-26): cada materia es "Calificada", "Pendiente", "No presentó"
 * (RN-27) o "Baja". Los términos con boleta congelada (RN-29) son la fuente oficial; el
 * Administrador puede corregir una calificación de esos términos SOLO con motivo (queda bitácora y
 * la boleta sube de revisión). La captura normal ya no se hace aquí, sino en Calificaciones.
 */
@Component({
  selector: 'shk-kardex-view',
  imports: [CardComponent, ButtonComponent, BadgeComponent, FormsModule, AcademicDocumentsComponent, HistoricalCaptureDialogComponent],
  templateUrl: './kardex-view.component.html',
  styleUrl: './kardex-view.component.css',
})
export class KardexViewComponent extends SubscriberComponent {
  readonly studentId = input.required<string>();

  /** Solo KardexAdminComponent lo enciende; aun así, corregir exige rol Administrator (el backend lo revalida). */
  readonly editable = input(false);

  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly auth = inject(AuthStore);
  private readonly refreshTick = signal(0);

  protected readonly sending = signal(false);
  protected readonly overrideEmail = signal('');
  protected readonly correction = signal<CorrectionDraft | null>(null);
  protected readonly savingCorrection = signal(false);
  /** RN-33 (ADR-024): diálogo de "Captura histórica" abierto. */
  protected readonly capturingHistory = signal(false);

  protected readonly isStaff = computed(() => this.auth.role() !== 'Student');
  protected readonly canCorrect = computed(() => this.editable() && this.auth.role() === 'Administrator');
  protected readonly format = formatGrade;

  protected readonly kardex = toSignal(
    combineLatest([toObservable(this.studentId), toObservable(this.refreshTick)]).pipe(
      switchMap(([id]) => this.api.get<KardexResponseDto>(`/kardex/${id}`).pipe(catchError(() => of<KardexResponseDto | null>(null)))),
    ),
    { initialValue: null as KardexResponseDto | null },
  );

  protected readonly currentTermLabel = computed(() => {
    const k = this.kardex();
    if (!k) return '';
    if (k.isGraduated) return 'Egresado';
    return k.currentTerm ? termLabel(k.plan, k.currentTerm) : 'N/D';
  });

  protected readonly correctionError = computed(() => {
    const draft = this.correction();
    if (!draft) return null;
    const parsed = parseGradeInput(draft.grade);
    if (parsed.kind === 'empty') return 'Escribe la nueva calificación.';
    if (parsed.kind === 'invalid') return parsed.message;
    return draft.reason.trim().length < 5 ? 'Escribe el motivo de la corrección.' : null;
  });

  protected modalityLabel(k: KardexResponseDto): string {
    return k.modality ? MODALITY_LABELS[k.modality] : 'N/D';
  }

  protected planLabel(k: KardexResponseDto): string {
    return k.plan ? STUDY_PLAN_LABELS[k.plan] : 'N/D';
  }

  protected statusTone(status: string): BadgeTone {
    switch (status) {
      case 'Calificada':
        return 'success';
      case 'Pendiente':
        return 'warning';
      default:
        return 'neutral';
    }
  }

  protected startCorrection(term: KardexTermGroupDto, row: KardexSubjectRowDto): void {
    if (!term.reportCardId) return;
    this.correction.set({ reportCardId: term.reportCardId, subjectId: row.subjectId, subjectName: row.subjectName, grade: formatGrade(row.grade), reason: '' });
  }

  protected isCorrecting(term: KardexTermGroupDto, row: KardexSubjectRowDto): boolean {
    const draft = this.correction();
    return !!draft && draft.reportCardId === term.reportCardId && draft.subjectId === row.subjectId;
  }

  protected updateCorrection(patch: Partial<Pick<CorrectionDraft, 'grade' | 'reason'>>): void {
    this.correction.update((draft) => (draft ? { ...draft, ...patch } : draft));
  }

  protected saveCorrection(): void {
    const draft = this.correction();
    const parsed = draft ? parseGradeInput(draft.grade) : null;
    if (!draft || !parsed || parsed.kind !== 'ok' || this.correctionError()) return;

    const body: ReportCardCorrectionRequestDto = { subjectId: draft.subjectId, grade: parsed.captured, reason: draft.reason.trim() };
    this.savingCorrection.set(true);
    this.subs.sink = this.api
      .post<void>(`/academic/report-cards/${draft.reportCardId}/corrections`, body)
      .pipe(
        tap({
          next: () => {
            this.toast.success(`Calificación de "${draft.subjectName}" corregida; la boleta se reemitió con una nueva revisión.`);
            this.correction.set(null);
            this.refreshTick.update((n) => n + 1);
          },
          error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo corregir la calificación.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.savingCorrection.set(false));
  }

  protected onHistoricalCaptured(): void {
    this.capturingHistory.set(false);
    this.refreshTick.update((n) => n + 1);
  }

  protected sendEmail(): void {
    this.sending.set(true);
    const email = this.overrideEmail().trim();
    this.subs.sink = this.api
      .post<{ sentTo: string }>(`/kardex/${this.studentId()}/email`, { email: email || null })
      .pipe(
        tap({
          next: (r) => this.toast.success(`Documento enviado a ${r.sentTo}.`),
          error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo enviar por correo.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.sending.set(false));
  }
}
