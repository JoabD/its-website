import { Component, computed, inject, input, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Observable, of } from 'rxjs';
import { catchError, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { KardexResponseDto } from '../../../api/schema';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { downloadBlob, termUnit } from '../../../domain/grades';

type Busy = 'card' | 'kardex' | 'diploma' | 'certificate' | null;

/**
 * Documentos académicos de un alumno (ADR-021/ADR-023): boleta por término congelado (selector),
 * Kardex oficial — deshabilitado con explicación mientras falten boletas (RN-30) — o constancia de
 * estudios. Lo usan la vista de Kardex (admin y "Mi Kardex") y las acciones de cada alumno.
 * `studentId` puede ser "me" (el alumno descarga los suyos).
 */
@Component({
  selector: 'shk-academic-documents',
  imports: [FormsModule, ButtonComponent],
  templateUrl: './academic-documents.component.html',
  styleUrl: './academic-documents.component.css',
})
export class AcademicDocumentsComponent extends SubscriberComponent {
  readonly kardex = input.required<KardexResponseDto>();
  readonly studentId = input.required<string>();
  readonly compact = input(false);

  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);

  protected readonly busy = signal<Busy>(null);
  protected readonly selectedCardId = signal<string>('');

  protected readonly frozenTerms = computed(() => this.kardex().terms.filter((t) => t.isFrozen && t.reportCardId));

  protected readonly kardexHint = computed(() => {
    const k = this.kardex();
    if (k.officialKardexAvailable) return null;
    const unit = termUnit(k.plan).toLowerCase();
    return `El Kardex oficial requiere las boletas de los 6 ${unit}s (faltan: ${k.missingTerms.join(', ')}). Mientras tanto, emite una constancia de estudios.`;
  });

  protected readonly canIssueCertificate = computed(() => !this.kardex().isGraduated);

  protected downloadCard(): void {
    const id = this.selectedCardId() || this.frozenTerms().at(-1)?.reportCardId;
    const term = this.frozenTerms().find((t) => t.reportCardId === id);
    if (!id || !term) return;
    this.download('card', this.api.getBlob(`/kardex/report-cards/${id}/pdf`), `Boleta-${this.kardex().enrollmentNumber}-${term.termNumber}.pdf`);
  }

  protected downloadKardex(): void {
    if (!this.kardex().officialKardexAvailable) return;
    this.download('kardex', this.api.getBlob(`/kardex/${this.studentId()}/pdf`), `Kardex-${this.kardex().enrollmentNumber}.pdf`);
  }

  /** ADR-037: diploma de conclusión; mismo requisito que el Kardex oficial (formación completa). */
  protected downloadDiploma(): void {
    if (!this.kardex().officialKardexAvailable) return;
    this.download('diploma', this.api.getBlob(`/kardex/${this.studentId()}/diploma/pdf`), `Diploma-${this.kardex().enrollmentNumber}.pdf`);
  }

  protected downloadCertificate(): void {
    this.download('certificate', this.api.getBlob(`/kardex/${this.studentId()}/constancia/pdf`), `Constancia-${this.kardex().enrollmentNumber}.pdf`);
  }

  private download(kind: Exclude<Busy, null>, request: Observable<Blob>, fileName: string): void {
    this.busy.set(kind);
    this.subs.sink = request
      .pipe(
        tap({
          next: (blob) => downloadBlob(blob, fileName),
          error: () => this.toast.error('No se pudo generar el documento.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.busy.set(null));
  }
}
