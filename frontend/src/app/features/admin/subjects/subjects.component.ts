import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { of } from 'rxjs';
import { catchError, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { CurriculumSyncResultDto, SubjectAdminItemDto, SubjectOrderItemDto } from '../../../api/schema';
import { SubscriberComponent } from '../../../shared/base/subscriber.component';
import { IconComponent } from '../../../shared/ui/icon/icon.component';
import { TooltipDirective } from '../../../shared/ui/tooltip/tooltip.directive';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { termLabel } from '../../../domain/grades';
import { SubjectFormDialogComponent, SubjectFormMode } from './subject-form-dialog.component';

type PlanTab = 'Quarterly' | 'Semester' | 'Diploma';

interface TermGroup {
  readonly term: number | null;
  readonly label: string;
  readonly subjects: SubjectAdminItemDto[];
}

/**
 * Materias (ADR-021): módulo propio en el menú lateral — antes vivía en Configuración → Catálogo
 * de materias, y "Materias" era la pantalla de asignar profesores (retirada temporalmente, ADR-022).
 * Agrupa por plan y cuatrimestre/semestre con el orden editable (el mismo orden que usan la matriz
 * de calificaciones, la plantilla de Excel y las boletas), alta/edición, activar/desactivar,
 * publicar temario y eliminar (el backend lo rechaza si ya hay calificaciones: Subject.HasGrades).
 * "Sincronizar materias" inscribe a los alumnos actuales en lo que les falte (RN-31).
 */
@Component({
  selector: 'shk-subjects',
  imports: [ButtonComponent, FormsModule, IconComponent, TooltipDirective, SubjectFormDialogComponent],
  templateUrl: './subjects.component.html',
  styleUrl: './subjects.component.css',
})
export class SubjectsComponent extends SubscriberComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly refreshTick = signal(0);

  protected readonly tab = signal<PlanTab>('Quarterly');
  protected readonly searchText = signal('');
  protected readonly showInactive = signal(false);
  protected readonly busyId = signal<string | null>(null);
  protected readonly syncing = signal(false);
  protected readonly savingOrder = signal(false);
  protected readonly formMode = signal<SubjectFormMode | null>(null);

  /** Orden editado localmente (subjectId → displayOrder) hasta "Guardar orden". */
  protected readonly orderDraft = signal<Record<string, number>>({});

  protected readonly subjects = toSignal(
    toObservable(this.refreshTick).pipe(
      switchMap(() =>
        this.api.get<SubjectAdminItemDto[]>('/catalog/subjects/admin').pipe(
          tap(() => this.orderDraft.set({})),
          catchError(() => of<SubjectAdminItemDto[] | null>(null)),
        ),
      ),
    ),
    { initialValue: null as SubjectAdminItemDto[] | null },
  );

  protected readonly loading = computed(() => this.subjects() === null);

  protected readonly orderDirty = computed(() => Object.keys(this.orderDraft()).length > 0);

  protected readonly counts = computed(() => {
    const all = this.subjects() ?? [];
    return {
      Quarterly: all.filter((s) => s.programType === 'Quarterly' && s.plan === 'Quarterly').length,
      Semester: all.filter((s) => s.programType === 'Quarterly' && s.plan === 'Semester').length,
      Diploma: all.filter((s) => s.programType === 'Diploma').length,
    };
  });

  protected readonly groups = computed<TermGroup[]>(() => {
    const tab = this.tab();
    const search = this.searchText().trim().toLowerCase();
    const draft = this.orderDraft();
    const visible = (this.subjects() ?? [])
      .filter((s) => (tab === 'Diploma' ? s.programType === 'Diploma' : s.programType === 'Quarterly' && s.plan === tab))
      .filter((s) => this.showInactive() || s.isActive)
      .filter((s) => !search || s.name.toLowerCase().includes(search) || s.code.toLowerCase().includes(search))
      .map((s): SubjectAdminItemDto => ({ ...s, displayOrder: draft[s.id] ?? s.displayOrder }));

    const byOrder = (a: SubjectAdminItemDto, b: SubjectAdminItemDto) => a.displayOrder - b.displayOrder || a.name.localeCompare(b.name);
    if (tab === 'Diploma') {
      return [{ term: null, label: 'Diplomados', subjects: [...visible].sort(byOrder) }];
    }

    return [1, 2, 3, 4, 5, 6].map((term) => ({
      term,
      label: termLabel(tab, term),
      subjects: visible.filter((s) => s.termNumber === term).sort(byOrder),
    }));
  });

  protected setTab(tab: PlanTab): void {
    if (this.orderDirty() && !confirm('Tienes cambios de orden sin guardar. ¿Descartarlos?')) return;
    this.orderDraft.set({});
    this.tab.set(tab);
  }

  /** Intercambia el orden con la materia vecina del mismo grupo (solo local hasta guardar). */
  protected move(group: TermGroup, index: number, delta: -1 | 1): void {
    const target = index + delta;
    if (target < 0 || target >= group.subjects.length) return;

    // Normaliza a 1..n para que dos materias con el mismo número no se queden "pegadas".
    const ordered = [...group.subjects];
    [ordered[index], ordered[target]] = [ordered[target]!, ordered[index]!];
    const original = new Map((this.subjects() ?? []).map((s) => [s.id, s.displayOrder]));
    this.orderDraft.update((draft) => {
      const next = { ...draft };
      ordered.forEach((subject, i) => {
        const order = i + 1;
        if (original.get(subject.id) === order) delete next[subject.id];
        else next[subject.id] = order;
      });
      return next;
    });
  }

  protected discardOrder(): void {
    this.orderDraft.set({});
  }

  protected saveOrder(): void {
    const items: SubjectOrderItemDto[] = Object.entries(this.orderDraft()).map(([subjectId, displayOrder]) => ({ subjectId, displayOrder }));
    if (items.length === 0) return;

    this.savingOrder.set(true);
    this.subs.sink = this.api
      .put<void>('/catalog/subjects/order', { items })
      .pipe(
        tap({
          next: () => {
            this.toast.success('Orden guardado. Se usa en la matriz de calificaciones, la plantilla de Excel y las boletas.');
            this.refresh();
          },
          error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo guardar el orden.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.savingOrder.set(false));
  }

  protected openCreate(): void {
    const tab = this.tab();
    this.formMode.set({ kind: 'create', plan: tab === 'Semester' ? 'Semester' : 'Quarterly', diploma: tab === 'Diploma' });
  }

  protected openEdit(subject: SubjectAdminItemDto): void {
    this.formMode.set({ kind: 'edit', subject });
  }

  protected onSaved(): void {
    this.formMode.set(null);
    this.refresh();
  }

  protected toggleActive(subject: SubjectAdminItemDto): void {
    const activating = !subject.isActive;
    const message = activating
      ? `¿Reactivar "${subject.name}"? Los alumnos de su ${subject.plan === 'Semester' ? 'semestre' : 'cuatrimestre'} quedarán inscritos en ella.`
      : `¿Desactivar "${subject.name}"? Deja de aparecer en la matriz, la plantilla y las boletas nuevas; las calificaciones ya capturadas se conservan.`;
    if (!confirm(message)) return;

    this.runOnSubject(subject, this.api.put<void>(`/catalog/subjects/${subject.id}/active`, { isActive: activating }),
      activating ? 'Materia reactivada.' : 'Materia desactivada.', 'No se pudo cambiar el estado de la materia.');
  }

  protected remove(subject: SubjectAdminItemDto): void {
    if (!confirm(`¿Eliminar "${subject.name}" definitivamente? Si ya tiene calificaciones el sistema no lo permitirá — en ese caso, desactívala.`)) return;
    this.runOnSubject(subject, this.api.delete<void>(`/catalog/subjects/${subject.id}`), 'Materia eliminada.', 'No se pudo eliminar la materia.');
  }

  protected sync(): void {
    if (!confirm('Esto inscribe a cada alumno activo en las materias de su cuatrimestre/semestre actual que todavía no tenga, dentro del periodo activo. ¿Continuar?')) return;

    this.syncing.set(true);
    this.subs.sink = this.api
      .post<CurriculumSyncResultDto>('/catalog/subjects/sync-students', {})
      .pipe(
        tap({
          next: (r) =>
            this.toast.success(`Sincronización lista: ${r.studentsProcessed} alumnos revisados, ${r.enrollmentsCreated} inscripciones nuevas.`),
          error: (error) => this.toast.error(error?.error?.detail ?? 'No se pudo sincronizar.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.syncing.set(false));
  }

  protected termNoun(): string {
    return this.tab() === 'Semester' ? 'semestre' : 'cuatrimestre';
  }

  private runOnSubject(subject: SubjectAdminItemDto, request: ReturnType<ApiClient['put']>, ok: string, fail: string): void {
    this.busyId.set(subject.id);
    this.subs.sink = request
      .pipe(
        tap({
          next: () => {
            this.toast.success(ok);
            this.refresh();
          },
          error: (error) => this.toast.error(error?.error?.detail ?? fail),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => this.busyId.set(null));
  }

  private refresh(): void {
    this.refreshTick.update((n) => n + 1);
  }
}
