import { DecimalPipe } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { combineLatest, of } from 'rxjs';
import { catchError, switchMap, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import {
  BillingSummaryResponseDto,
  CurrentPeriodResponseDto,
  PagedResultDto,
  RegionListItemDto,
  StudentPaymentRowDto,
} from '../../../api/schema';
import { FormsModule } from '@angular/forms';
import { IconComponent } from '../../../shared/ui/icon/icon.component';
import { TooltipDirective } from '../../../shared/ui/tooltip/tooltip.directive';
import { FilterToggleComponent } from '../../../shared/ui/filter-toggle/filter-toggle.component';
import { PaginatorComponent } from '../../../shared/ui/paginator/paginator.component';
import { createPager } from '../../../shared/ui/paginator/pager';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { PaymentDetailDrawerComponent } from './payment-detail-drawer.component';

const MONTH_NAMES = ['ene', 'feb', 'mar', 'abr', 'may', 'jun', 'jul', 'ago', 'sep', 'oct', 'nov', 'dic'];

function formatMonthCode(monthCode: string): string {
  if (monthCode.length !== 6) return monthCode;
  const year = monthCode.slice(0, 4);
  const month = Number(monthCode.slice(4, 6));
  return `${MONTH_NAMES[month - 1] ?? monthCode}. ${year}`;
}

/**
 * Panel de verificación de pagos (docs/Plan-Panel-Pagos.md), fase 1: además de la matriz por
 * mes-cuatrimestre que ya existía (marcar/revertir pagos, emitir avisos), se agregan:
 *  - Filtros por región y por mes específico (antes la matriz nunca mandaba `periodId`, así que la
 *    tabla siempre quedaba vacía — se corrige aquí cargando primero el periodo activo).
 *  - Búsqueda por nombre/matrícula sobre la matriz ya cargada (mismo patrón que StudentsComponent).
 *  - Recibo: dos botones explícitos en el drawer — "Enviar por correo y descargar" (correo automático
 *    + descarga del PDF en el mismo clic) y "Enviar por WhatsApp" (abre wa.me con el mensaje armado,
 *    100% en el cliente) — Opción C del plan (un clic humano en WhatsApp, cero en email).
 *  - Resumen financiero del mes seleccionado (cobrado vs. esperado, por región).
 *
 * RN-09: todos los filtros de región son de conveniencia en el cliente — el backend siempre acota
 * de verdad a la región del RegionalCoordinator/Secretary en el handler, nunca confía en esto.
 *
 * Rediseño de interacción (feedback real): antes cada celda de la matriz era clickeable para
 * marcar/revertir el pago — funcional, pero nada en el badge "Pendiente" sugería que se podía
 * hacer clic ahí. Ahora la matriz es de solo lectura (un vistazo rápido del cuatrimestre completo)
 * y clic en la FILA de un alumno abre <shk-payment-detail-drawer> con una cuadrícula mes por mes
 * donde cada acción (marcar, revertir, enviar recibo) es un botón explícito con texto.
 */
@Component({
  selector: 'shk-payments',
  imports: [ButtonComponent, FormsModule, IconComponent, TooltipDirective, PaginatorComponent, FilterToggleComponent, DecimalPipe, PaymentDetailDrawerComponent],
  templateUrl: './payments.component.html',
  styleUrl: './payments.component.css',
})
export class PaymentsComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);

  protected readonly issuing = signal(false);
  protected readonly refreshTick = signal(0);

  protected readonly searchText = signal('');
  protected readonly regionFilter = signal<string | null>(null);
  protected readonly filtersOpen = signal(false);
  protected readonly balanceFilter = signal<'paid' | 'due' | null>(null);
  protected readonly selectedMonth = signal<string | null>(null);

  /** Alumno cuyo drawer de detalle está abierto (por id, no por referencia — así el drawer siempre
   * recibe la fila fresca de `matrix()` después de marcar/revertir/enviar un recibo, en vez de
   * quedarse con una copia vieja de `paidByMonth`). */
  protected readonly selectedStudentId = signal<string | null>(null);

  protected readonly regions = toSignal(
    this.api.get<RegionListItemDto[]>('/catalog/regions').pipe(catchError(() => of<RegionListItemDto[]>([]))),
    { initialValue: [] as RegionListItemDto[] },
  );

  protected readonly period = toSignal(
    this.api.get<CurrentPeriodResponseDto | null>('/academic/periods/current').pipe(
      tap((p) => {
        if (p && !this.selectedMonth() && p.monthCodes.length > 0) {
          const todayCode = this.currentMonthCode();
          const lastMonth = p.monthCodes[p.monthCodes.length - 1] ?? null;
          this.selectedMonth.set(p.monthCodes.includes(todayCode) ? todayCode : lastMonth);
        }
      }),
      // Nota: el mes SELECCIONADO por defecto (para el resumen financiero) usa `monthCodes` (meses ya
      // transcurridos) a propósito — no tiene sentido mostrar "cobranza esperada" de un mes futuro.
      // `allMonthCodes` solo se usa para las COLUMNAS de la matriz/drawer, donde sí queremos dejar
      // marcar por adelantado.
      catchError(() => of(null)),
    ),
    { initialValue: null },
  );

  protected readonly matrix = toSignal(
    combineLatest([toObservable(this.refreshTick), toObservable(this.period)]).pipe(
      switchMap(([, period]) => {
        if (!period) return of<PagedResultDto<StudentPaymentRowDto>>({ items: [], page: 1, pageSize: 500, totalItems: 0, totalPages: 0, months: [] });
        return this.api
          .get<PagedResultDto<StudentPaymentRowDto>>('/payments/matrix', { periodId: period.id, page: 1, pageSize: 500 })
          .pipe(catchError(() => of<PagedResultDto<StudentPaymentRowDto>>({ items: [], page: 1, pageSize: 500, totalItems: 0, totalPages: 0, months: [] })));
      }),
    ),
    { initialValue: null },
  );

  protected readonly summary = toSignal(
    combineLatest([toObservable(this.refreshTick), toObservable(this.selectedMonth), toObservable(this.regionFilter)]).pipe(
      switchMap(([, monthCode, regionId]) => {
        if (!monthCode) return of<BillingSummaryResponseDto | null>(null);
        return this.api
          .get<BillingSummaryResponseDto>('/payments/summary', { monthCode, regionId: regionId ?? undefined })
          .pipe(catchError(() => of<BillingSummaryResponseDto | null>(null)));
      }),
    ),
    { initialValue: null },
  );

  protected readonly filteredRows = computed(() => {
    const items = this.matrix()?.items ?? [];
    const search = this.searchText().trim().toLowerCase();
    const region = this.regionFilter();

    return items.filter((row) => {
      const matchesSearch = !search || row.studentName.toLowerCase().includes(search) || String(row.enrollmentNumber).includes(search);
      const matchesRegion = !region || this.regions().find((r) => r.id === region)?.name === row.regionName;
      const balance = this.balanceFilter();
      const matchesBalance = !balance || (balance === 'paid' ? row.monthsDue.length === 0 : row.monthsDue.length > 0);
      return matchesSearch && matchesRegion && matchesBalance;
    }).sort((a, b) => a.studentName.localeCompare(b.studentName, 'es'));
  });

  /** ADR-034: 10 por página; vuelve a la 1 al cambiar búsqueda o filtros. */
  protected readonly pager = createPager(
    () => this.filteredRows(),
    () => [this.searchText(), this.regionFilter(), this.balanceFilter()],
  );

  /** Fila fresca (de `matrix()`, no una copia) del alumno seleccionado — null si no hay ninguno abierto. */
  protected readonly selectedStudent = computed<StudentPaymentRowDto | null>(() => {
    const id = this.selectedStudentId();
    if (!id) return null;
    return this.matrix()?.items.find((row) => row.studentId === id) ?? null;
  });

  protected formatMonth(monthCode: string): string {
    return formatMonthCode(monthCode);
  }

  /** Reemplaza las columnas de mes en la tabla (feedback real: nadie las necesitaba de un vistazo,
   * y sobrecargaban la fila) por un conteo simple de meses pendientes del cuatrimestre completo. */
  protected monthsDueCount(row: StudentPaymentRowDto): number {
    return row.monthsDue.length;
  }

  private currentMonthCode(): string {
    const now = new Date();
    return `${now.getFullYear()}${String(now.getMonth() + 1).padStart(2, '0')}`;
  }

  protected issueNotices(): void {
    this.issuing.set(true);

    this.api.post('/payments/notices', {}).pipe(
      tap({
        next: () => {
          this.toast.success('Avisos de adeudo emitidos.');
          this.refreshTick.update((n) => n + 1);
        },
        error: () => this.toast.error('No se pudieron emitir los avisos.'),
      }),
      catchError(() => of(null)),
    ).subscribe(() => this.issuing.set(false));
  }
}
