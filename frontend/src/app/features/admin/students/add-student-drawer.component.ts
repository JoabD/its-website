import { Component, ElementRef, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { of } from 'rxjs';
import { catchError, map } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import {
  CreateStudentRequestDto,
  CreateStudentResponseDto,
  ImportStudentsResponseDto,
  ModalityDto,
  RegionListItemDto,
  StudentImportTemplateResponseDto,
  StudyPlanDto,
} from '../../../api/schema';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { InputComponent } from '../../../shared/ui/input/input.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { SwipeToCloseDirective } from '../../../shared/gestures/swipe-to-close.directive';

type AddStudentTab = 'manual' | 'excel';

/**
 * Alumnos → "Agregar alumno": drawer con dos formas de alta (RN de producto, no vienen de una
 * solicitud pública): manual (formulario directo, con Plan y cuatrimestre/semestre a elegir) o
 * masiva por Excel/CSV (mismo patrón de reporte fila-a-fila que Pagos → Importar). Estructura
 * calcada de ApplicationReviewDrawerComponent (encabezado/cuerpo/pie fijos, Esc cierra, foco
 * regresa a quien abrió el drawer) para mantener consistencia visual entre ambos drawers.
 *
 * Usabilidad móvil (2026-09): shkSwipeToClose agrega el gesto de "deslizar para cerrar" con el dedo
 * en pantallas angostas (ver swipe-to-close.directive.ts) — en escritorio no cambia nada.
 */
@Component({
  selector: 'shk-add-student-drawer',
  imports: [ButtonComponent, InputComponent, FormsModule, SwipeToCloseDirective],
  templateUrl: './add-student-drawer.component.html',
  styleUrl: './add-student-drawer.component.css',
})
export class AddStudentDrawerComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly panelRef = viewChild<ElementRef<HTMLElement>>('panel');

  readonly open = input<boolean>(false);
  readonly close = output<void>();
  readonly added = output<void>();

  protected readonly tab = signal<AddStudentTab>('manual');
  protected readonly submitting = signal(false);

  protected readonly manualFullName = signal('');
  protected readonly manualEmail = signal('');
  protected readonly manualPhone = signal('');
  protected readonly manualBirthDate = signal('');
  protected readonly manualRegionId = signal('');
  protected readonly manualModality = signal<ModalityDto>('Onsite');
  protected readonly manualPlan = signal<StudyPlanDto>('Quarterly');
  protected readonly manualCurrentTerm = signal(1);
  protected readonly manualError = signal<string | null>(null);

  protected readonly selectedFile = signal<File | null>(null);
  protected readonly selectedFileName = signal<string | null>(null);
  protected readonly importResult = signal<ImportStudentsResponseDto | null>(null);
  protected readonly importError = signal<string | null>(null);

  protected readonly downloadingTemplate = signal(false);
  protected readonly templateError = signal<string | null>(null);

  protected readonly termOptions = () => Array.from({ length: 6 }, (_, i) => i + 1);

  private readonly regionsResource = toSignal(
    this.api.get<RegionListItemDto[]>('/catalog/regions').pipe(catchError(() => of<RegionListItemDto[]>([]))),
    { initialValue: [] as RegionListItemDto[] },
  );
  protected readonly regions = () => this.regionsResource();

  private lastFocusedElement: HTMLElement | null = null;

  constructor() {
    effect(() => {
      const isOpen = this.open();
      if (!isOpen) {
        if (this.lastFocusedElement) {
          this.lastFocusedElement.focus();
          this.lastFocusedElement = null;
        }
        return;
      }

      this.lastFocusedElement = (document.activeElement as HTMLElement) ?? null;
      this.resetForm();
      queueMicrotask(() => this.panelRef()?.nativeElement.focus());
    });
  }

  private resetForm(): void {
    this.tab.set('manual');
    this.manualFullName.set('');
    this.manualEmail.set('');
    this.manualPhone.set('');
    this.manualBirthDate.set('');
    this.manualRegionId.set('');
    this.manualModality.set('Onsite');
    this.manualPlan.set('Quarterly');
    this.manualCurrentTerm.set(1);
    this.manualError.set(null);
    this.selectedFile.set(null);
    this.selectedFileName.set(null);
    this.importResult.set(null);
    this.importError.set(null);
    this.downloadingTemplate.set(false);
    this.templateError.set(null);
  }

  protected downloadTemplate(): void {
    if (this.downloadingTemplate()) return;

    this.templateError.set(null);
    this.downloadingTemplate.set(true);
    this.api
      .get<StudentImportTemplateResponseDto>('/students/import/template')
      .pipe(
        map((response) => ({ ok: true as const, response })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.downloadingTemplate.set(false);
        if (!result.ok) {
          this.templateError.set(result.error?.error?.detail ?? 'No se pudo descargar la plantilla.');
          return;
        }
        this.downloadFile(
          result.response.contentBase64,
          result.response.fileName,
          'application/vnd.openxmlformats-officedocument.spreadsheetml.sheet',
        );
      });
  }

  protected onFileSelected(files: FileList | null): void {
    const file = files?.item(0) ?? null;
    this.selectedFile.set(file);
    this.selectedFileName.set(file?.name ?? null);
    this.importResult.set(null);
    this.importError.set(null);
  }

  protected submitManual(): void {
    this.manualError.set(null);

    if (!this.manualFullName().trim() || !this.manualBirthDate() || !this.manualRegionId()) {
      this.manualError.set('Completa todos los campos obligatorios.');
      return;
    }

    const body: CreateStudentRequestDto = {
      fullName: this.manualFullName().trim(),
      email: this.manualEmail().trim() || null,
      phone: this.manualPhone().trim() || null,
      birthDate: this.manualBirthDate(),
      regionId: this.manualRegionId(),
      modality: this.manualModality(),
      plan: this.manualPlan(),
      currentTerm: this.manualCurrentTerm(),
    };

    this.submitting.set(true);
    this.api
      .post<CreateStudentResponseDto>('/students', body)
      .pipe(
        map((response) => ({ ok: true as const, response })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.submitting.set(false);
        if (!result.ok) {
          this.manualError.set(result.error?.error?.detail ?? 'No se pudo agregar al alumno.');
          return;
        }
        this.toast.success(`Alumno agregado. Matrícula ${result.response.matricula}.`);
        this.added.emit();
        this.close.emit();
      });
  }

  protected submitImport(): void {
    const file = this.selectedFile();
    if (!file) return;

    this.importError.set(null);
    this.importResult.set(null);
    this.submitting.set(true);

    const formData = new FormData();
    formData.append('file', file);

    this.api
      .postForm<ImportStudentsResponseDto>('/students/import', formData)
      .pipe(
        map((response) => ({ ok: true as const, response })),
        catchError((error) => of({ ok: false as const, error })),
      )
      .subscribe((result) => {
        this.submitting.set(false);
        if (!result.ok) {
          this.importError.set(result.error?.error?.detail ?? 'No se pudo importar el archivo.');
          return;
        }
        this.importResult.set(result.response);
        if (result.response.importedRows > 0) {
          this.toast.success(`${result.response.importedRows} alumno(s) importado(s).`);
          this.added.emit();
        }
        if (result.response.errors.length > 0) {
          this.toast.error(`${result.response.errors.length} fila(s) con error — revisa el detalle.`);
        }
      });
  }

  /** Mismo patrón que payment-detail-drawer.downloadPdf: el archivo viaja en base64 dentro del JSON
   * (requiere Authorization, así que no puede ser un <a href> plano) y la descarga se dispara desde
   * JS creando un blob temporal. */
  private downloadFile(base64: string, fileName: string, contentType: string): void {
    const bytes = atob(base64);
    const buffer = new Uint8Array(bytes.length);
    for (let i = 0; i < bytes.length; i++) {
      buffer[i] = bytes.charCodeAt(i);
    }

    const blob = new Blob([buffer], { type: contentType });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName;
    anchor.click();
    URL.revokeObjectURL(url);
  }
}
