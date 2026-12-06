import { Component, ElementRef, effect, inject, input, output, signal, viewChild } from '@angular/core';
import { of } from 'rxjs';
import { catchError, tap } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { SendPaymentReceiptResponseDto, StudentPaymentRowDto } from '../../../api/schema';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { ToastService } from '../../../shared/ui/toast/toast.service';
import { SwipeToCloseDirective } from '../../../shared/gestures/swipe-to-close.directive';

const MONTH_NAMES = [
  'enero', 'febrero', 'marzo', 'abril', 'mayo', 'junio', 'julio', 'agosto', 'septiembre', 'octubre', 'noviembre', 'diciembre',
];

/** Cuota fija mensual (RN de negocio: $500 MXN, ver RegisterManualPaymentCommandHandler.FixedMonthlyQuota
 * en el backend). Se usa aquí solo para armar el texto del mensaje de WhatsApp en el cliente, sin
 * pedirle nada al backend — el botón de WhatsApp así abre al instante, sin esperar una respuesta. */
const FIXED_MONTHLY_QUOTA = 500;

function formatMonthLong(monthCode: string): string {
  if (monthCode.length !== 6) return monthCode;
  const year = monthCode.slice(0, 4);
  const month = Number(monthCode.slice(4, 6));
  return `${MONTH_NAMES[month - 1] ?? monthCode} ${year}`;
}

type MonthAction = 'mark' | 'undo' | 'receipt';

/**
 * Panel de verificación de pagos (docs/Plan-Panel-Pagos.md): drawer de detalle por alumno, con una
 * cuadrícula mes por mes — reemplaza el clic directo sobre la celda "Pendiente"/"Pagado" de la
 * matriz (poco intuitivo, según feedback real) por una pantalla dedicada donde cada acción tiene
 * su propio botón con texto e ícono, nunca un badge que "resulta" ser clickeable.
 *
 * Regla de diseño deliberada: marcar un mes como pagado NO envía el recibo automáticamente. Son
 * dos pasos a propósito — si alguien marca el mes equivocado, lo revierte sin que ya se le haya
 * mandado un correo/WhatsApp de confirmación al alumno. Para compensar la fricción, en cuanto se
 * marca un mes aparece de inmediato el botón "Enviar recibo" en ese mismo mes, sin tener que
 * buscarlo.
 */
@Component({
  selector: 'shk-payment-detail-drawer',
  imports: [ButtonComponent, SwipeToCloseDirective],
  templateUrl: './payment-detail-drawer.component.html',
  styleUrl: './payment-detail-drawer.component.css',
})
export class PaymentDetailDrawerComponent {
  private readonly api = inject(ApiClient);
  private readonly toast = inject(ToastService);
  private readonly panelRef = viewChild<ElementRef<HTMLElement>>('panel');

  readonly open = input<boolean>(false);
  readonly student = input<StudentPaymentRowDto | null>(null);
  readonly months = input<string[]>([]);
  readonly close = output<void>();
  readonly changed = output<void>();

  /** "<monthCode>" del mes en vuelo + qué acción, para deshabilitar solo ese mes mientras responde el backend. */
  private readonly busyMonth = signal<string | null>(null);
  private readonly busyAction = signal<MonthAction | null>(null);

  private lastFocusedElement: HTMLElement | null = null;

  constructor() {
    effect(() => {
      if (!this.open()) {
        if (this.lastFocusedElement) {
          this.lastFocusedElement.focus();
          this.lastFocusedElement = null;
        }
        return;
      }

      this.lastFocusedElement = (document.activeElement as HTMLElement) ?? null;
      queueMicrotask(() => this.panelRef()?.nativeElement.focus());
    });
  }

  protected formatMonth(monthCode: string): string {
    return formatMonthLong(monthCode);
  }

  protected isPaid(monthCode: string): boolean {
    return this.student()?.paidByMonth[monthCode] === true;
  }

  protected isOverdue(monthCode: string): boolean {
    const now = new Date();
    const currentCode = `${now.getFullYear()}${String(now.getMonth() + 1).padStart(2, '0')}`;
    return monthCode < currentCode;
  }

  protected isBusy(monthCode: string): boolean {
    return this.busyMonth() === monthCode;
  }

  protected activeAction(monthCode: string): MonthAction | null {
    return this.busyMonth() === monthCode ? this.busyAction() : null;
  }

  protected markPaid(monthCode: string): void {
    const s = this.student();
    if (!s || this.busyMonth() !== null) return;

    this.busyMonth.set(monthCode);
    this.busyAction.set('mark');

    this.api
      .post('/payments/manual', { studentId: s.studentId, monthCode })
      .pipe(
        tap({
          next: () => {
            this.toast.success(`${this.formatMonth(monthCode)} marcado como pagado.`);
            this.changed.emit();
          },
          error: () => this.toast.error('No se pudo registrar el pago.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => {
        this.busyMonth.set(null);
        this.busyAction.set(null);
      });
  }

  protected undo(monthCode: string): void {
    const s = this.student();
    if (!s || this.busyMonth() !== null) return;

    this.busyMonth.set(monthCode);
    this.busyAction.set('undo');

    this.api
      .delete('/payments/manual', { studentId: s.studentId, monthCode })
      .pipe(
        tap({
          next: () => {
            this.toast.success(`Se revirtió el pago de ${this.formatMonth(monthCode)}.`);
            this.changed.emit();
          },
          error: () => this.toast.error('No se pudo revertir el pago.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => {
        this.busyMonth.set(null);
        this.busyAction.set(null);
      });
  }

  /** Botón 1: genera el recibo, lo manda por correo (automático, vía outbox) y a la vez lo descarga
   * en el navegador del admin — así se puede confirmar/reenviar aunque el correo tarde en llegar. */
  protected sendReceiptByEmail(monthCode: string): void {
    const s = this.student();
    if (!s || this.busyMonth() !== null) return;

    this.busyMonth.set(monthCode);
    this.busyAction.set('receipt');

    this.api
      .post<SendPaymentReceiptResponseDto>('/payments/receipt', { studentId: s.studentId, monthCode })
      .pipe(
        tap({
          next: (response) => {
            if (response.sentTo) {
              this.toast.success(`Recibo enviado por correo a ${response.sentTo} y descargado.`);
            } else {
              this.toast.success('Recibo descargado (el alumno no tiene correo registrado, no se pudo enviar).');
            }
            this.downloadPdf(response.pdfBase64, response.fileName);
          },
          error: () => this.toast.error('No se pudo generar/enviar el recibo.'),
        }),
        catchError(() => of(null)),
      )
      .subscribe(() => {
        this.busyMonth.set(null);
        this.busyAction.set(null);
      });
  }

  /** Botón 2: abre WhatsApp (wa.me) con el mensaje ya armado — 100% en el cliente, con los datos que
   * ya trae la fila del alumno (teléfono, nombre) y la cuota fija, sin llamar al backend ni generar
   * el PDF de nuevo. Así abre al instante y no depende de que el correo se haya podido enviar. */
  protected sendReceiptByWhatsApp(monthCode: string): void {
    const s = this.student();
    if (!s) return;

    if (!s.phone) {
      this.toast.error('Este alumno no tiene un teléfono registrado.');
      return;
    }

    const message =
      `Hola ${s.studentName}, confirmamos tu pago de ${this.formatMonth(monthCode)} por $${FIXED_MONTHLY_QUOTA.toFixed(2)} MXN. ` +
      'Instituto Teológico Shekinah';
    const url = `https://wa.me/52${s.phone}?text=${encodeURIComponent(message)}`;
    window.open(url, '_blank', 'noopener');
  }

  private downloadPdf(base64: string, fileName: string): void {
    const bytes = atob(base64);
    const buffer = new Uint8Array(bytes.length);
    for (let i = 0; i < bytes.length; i++) {
      buffer[i] = bytes.charCodeAt(i);
    }

    const blob = new Blob([buffer], { type: 'application/pdf' });
    const url = URL.createObjectURL(blob);
    const anchor = document.createElement('a');
    anchor.href = url;
    anchor.download = fileName;
    anchor.click();
    URL.revokeObjectURL(url);
  }
}
