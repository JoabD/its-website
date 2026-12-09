import { Component, computed, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { toObservable, toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError, switchMap } from 'rxjs/operators';
import {
  CalendarEvent as NgxCalendarEvent,
  CalendarMonthViewComponent,
  CalendarPreviousViewDirective,
  CalendarNextViewDirective,
  CalendarTodayDirective,
  CalendarMonthViewDay,
} from 'angular-calendar';
import { ApiClient } from '../../../core/http/api-client';
import { CalendarEventDto } from '../../../api/schema';
import { AuthStore } from '../../../core/auth/auth.store';
import { CardComponent } from '../../../shared/ui/card/card.component';
import { ButtonComponent } from '../../../shared/ui/button/button.component';
import { CalendarEventDrawerComponent } from './calendar-event-drawer.component';

/**
 * Plan de control escolar, fase 7 — mejora visual: calendario institucional del panel admin
 * mostrado como cuadrícula de mes (angular-calendar), al estilo Google Calendar, en vez de la
 * lista cronológica original. Clic en un día vacío abre el drawer para publicar un evento nuevo
 * con esa fecha precargada; clic en un evento abre su detalle con opción de eliminar. Reutiliza el
 * mismo hash determinístico región→color que /calendario (público) para que el mismo color de
 * sede se vea igual en ambas pantallas.
 */
@Component({
  selector: 'shk-calendar-admin',
  imports: [DatePipe, CardComponent, ButtonComponent, CalendarMonthViewComponent, CalendarPreviousViewDirective, CalendarNextViewDirective, CalendarTodayDirective, CalendarEventDrawerComponent],
  templateUrl: './calendar-admin.component.html',
  styleUrl: './calendar-admin.component.css',
})
export class CalendarAdminComponent {
  private readonly api = inject(ApiClient);
  protected readonly auth = inject(AuthStore);

  private static readonly PALETTE = ['#c8a250', '#4a7c8c', '#8c4a6a', '#4a8c5f', '#8c6a4a', '#5a4a8c', '#8c4a4a', '#4a648c'];

  protected readonly viewDate = signal(new Date());
  protected readonly refreshTick = signal(0);

  protected readonly drawerOpen = signal(false);
  protected readonly drawerMode = signal<'create' | 'view'>('create');
  protected readonly drawerEvent = signal<CalendarEventDto | null>(null);
  protected readonly drawerDefaultDate = signal<Date | null>(null);

  // Rango consultado: el mes visible con una semana de colchón a cada lado, para cubrir los días
  // de los meses adyacentes que la cuadrícula también muestra.
  private readonly range = computed(() => {
    const d = this.viewDate();
    const from = new Date(d.getFullYear(), d.getMonth(), 1);
    from.setDate(from.getDate() - 7);
    const to = new Date(d.getFullYear(), d.getMonth() + 1, 0);
    to.setDate(to.getDate() + 7);
    return { from, to };
  });

  private readonly events = toSignal(
    toObservable(computed(() => ({ range: this.range(), tick: this.refreshTick() }))).pipe(
      switchMap(({ range }) =>
        this.api
          .get<CalendarEventDto[]>('/calendar', { from: range.from.toISOString(), to: range.to.toISOString() })
          .pipe(catchError(() => of<CalendarEventDto[]>([]))),
      ),
    ),
    { initialValue: [] as CalendarEventDto[] },
  );

  protected readonly monthLabel = computed(() =>
    this.viewDate().toLocaleDateString('es-MX', { month: 'long', year: 'numeric' }),
  );

  protected readonly regionesActivas = computed(() => {
    const nombres = new Set<string>();
    for (const evento of this.events()) {
      if (evento.regionName) nombres.add(evento.regionName);
    }
    return [...nombres].sort();
  });

  protected readonly ngxEvents = computed<NgxCalendarEvent[]>(() =>
    this.events().map((e) => {
      const color = e.regionName ? this.colorFor(e.regionName) : '#8994a8';
      return {
        id: e.id,
        title: e.title,
        start: new Date(e.startAtUtc),
        end: e.endAtUtc ? new Date(e.endAtUtc) : undefined,
        color: { primary: color, secondary: `color-mix(in srgb, ${color} 15%, white)` },
        meta: e,
      };
    }),
  );

  protected onDayClicked(day: CalendarMonthViewDay): void {
    this.openCreate(day.date);
  }

  protected onEventClicked(event: NgxCalendarEvent): void {
    this.drawerMode.set('view');
    this.drawerEvent.set((event.meta as CalendarEventDto) ?? null);
    this.drawerDefaultDate.set(null);
    this.drawerOpen.set(true);
  }

  protected openCreate(date: Date | null): void {
    this.drawerMode.set('create');
    this.drawerEvent.set(null);
    this.drawerDefaultDate.set(date);
    this.drawerOpen.set(true);
  }

  protected colorFor(regionName: string): string {
    let hash = 0;
    for (let i = 0; i < regionName.length; i++) {
      hash = (hash * 31 + regionName.charCodeAt(i)) >>> 0;
    }
    return CalendarAdminComponent.PALETTE[hash % CalendarAdminComponent.PALETTE.length] ?? '#c8a250';
  }
}
