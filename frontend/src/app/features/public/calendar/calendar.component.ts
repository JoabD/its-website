import { Component, computed, inject } from '@angular/core';
import { RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { CalendarEventDto } from '../../../api/schema';

interface CalendarDay {
  key: string;
  dayNumber: string;
  monthLabel: string;
  weekdayLabel: string;
  events: CalendarEventDto[];
}

/**
 * Plan de control escolar, fase 7: calendario institucional público — se consulta SIN necesidad de
 * iniciar sesión (confirmado por el usuario, análogo a /programas). Cada evento con región asignada
 * recibe un distintivo de color propio de esa sede (regionColor), calculado de forma determinística
 * a partir del nombre para que la misma región siempre luzca el mismo color sin necesitar catálogo
 * aparte. Los eventos generales/institucionales (sin región) se muestran sin distintivo.
 */
@Component({
  selector: 'shk-public-calendar',
  imports: [RouterLink],
  templateUrl: './calendar.component.html',
  styleUrl: './calendar.component.css',
})
export class PublicCalendarComponent {
  private readonly api = inject(ApiClient);

  private static readonly PALETTE = ['#c8a250', '#4a7c8c', '#8c4a6a', '#4a8c5f', '#8c6a4a', '#5a4a8c', '#8c4a4a', '#4a648c'];

  protected readonly events = toSignal(
    this.api.get<CalendarEventDto[]>('/calendar').pipe(catchError(() => of<CalendarEventDto[]>([]))),
    { initialValue: [] as CalendarEventDto[] },
  );

  protected readonly regionesActivas = computed(() => {
    const nombres = new Set<string>();
    for (const evento of this.events()) {
      if (evento.regionName) nombres.add(evento.regionName);
    }
    return [...nombres].sort();
  });

  protected readonly dias = computed<CalendarDay[]>(() => {
    const porDia = new Map<string, CalendarEventDto[]>();
    for (const evento of this.events()) {
      const key = evento.startAtUtc.slice(0, 10);
      porDia.set(key, [...(porDia.get(key) ?? []), evento]);
    }

    return [...porDia.entries()]
      .sort(([a], [b]) => a.localeCompare(b))
      .map(([key, events]) => {
        const fecha = new Date(`${key}T00:00:00Z`);
        return {
          key,
          dayNumber: fecha.getUTCDate().toString().padStart(2, '0'),
          monthLabel: fecha.toLocaleDateString('es-MX', { month: 'short', timeZone: 'UTC' }).replace('.', ''),
          weekdayLabel: fecha.toLocaleDateString('es-MX', { weekday: 'short', timeZone: 'UTC' }).replace('.', ''),
          events,
        };
      });
  });

  protected colorFor(regionName: string): string {
    let hash = 0;
    for (let i = 0; i < regionName.length; i++) {
      hash = (hash * 31 + regionName.charCodeAt(i)) >>> 0;
    }
    return PublicCalendarComponent.PALETTE[hash % PublicCalendarComponent.PALETTE.length] ?? '#c8a250';
  }

  protected formatShort(isoDate: string): string {
    return new Date(isoDate).toLocaleDateString('es-MX', { day: '2-digit', month: 'short', timeZone: 'UTC' });
  }
}
