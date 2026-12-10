import { DOCUMENT, NgTemplateOutlet } from '@angular/common';
import { Component, computed, inject, signal } from '@angular/core';
import { RouterLink } from '@angular/router';
import { toSignal } from '@angular/core/rxjs-interop';
import { of } from 'rxjs';
import { catchError } from 'rxjs/operators';
import { ApiClient } from '../../../core/http/api-client';
import { CalendarEventDto } from '../../../api/schema';

/** Region filter: every event, only institutional ones (no region) or one region by name. */
export type RegionFilter = 'all' | 'institutional' | { readonly region: string };

interface EventView {
  readonly event: CalendarEventDto;
  readonly dayKey: string;
  readonly anchorId: string | null;
  readonly dayNumber: string;
  readonly monthLabel: string;
  readonly weekdayLabel: string;
  readonly isNext: boolean;
}

interface MonthGroup {
  readonly key: string;
  readonly label: string;
  readonly events: readonly EventView[];
}

interface MiniDay {
  readonly key: string;
  readonly day: number;
  readonly inMonth: boolean;
  readonly hasEvents: boolean;
  readonly isNext: boolean;
  readonly isToday: boolean;
}

const PALETTE = ['#c8a250', '#4a7c8c', '#8c4a6a', '#4a8c5f', '#8c6a4a', '#5a4a8c', '#8c4a4a', '#4a648c'];

/** Same deterministic color per region name as before ADR-036, so a region keeps its color. */
export function regionColor(regionName: string): string {
  let hash = 0;
  for (let i = 0; i < regionName.length; i++) {
    hash = (hash * 31 + regionName.charCodeAt(i)) >>> 0;
  }
  return PALETTE[hash % PALETTE.length] ?? '#c8a250';
}

export function matchesRegion(event: CalendarEventDto, filter: RegionFilter): boolean {
  if (filter === 'all') return true;
  if (filter === 'institutional') return !event.regionName;
  return event.regionName === filter.region;
}

function utcDate(dayKey: string): Date {
  return new Date(`${dayKey}T00:00:00Z`);
}

function pad(value: number): string {
  return value.toString().padStart(2, '0');
}

/**
 * Public institutional calendar (ADR-036). No login needed. The API already returns only upcoming
 * events (from today, Mexico time). Desktop: aside with a mini month calendar, region filter and a
 * CTA; events grouped by month on the right. Phones: sticky region pills, a featured "Próximo" card
 * and compact event cards. Day keys use the UTC date of `startAtUtc`, as before.
 */
@Component({
  selector: 'shk-public-calendar',
  imports: [RouterLink, NgTemplateOutlet],
  templateUrl: './calendar.component.html',
  styleUrl: './calendar.component.css',
})
export class PublicCalendarComponent {
  private readonly api = inject(ApiClient);
  private readonly document = inject(DOCUMENT);

  protected readonly weekdayInitials = ['L', 'M', 'M', 'J', 'V', 'S', 'D'];

  /** `null` while the request is in flight. */
  protected readonly events = toSignal(
    this.api.get<CalendarEventDto[]>('/calendar').pipe(catchError(() => of<CalendarEventDto[]>([]))),
    { initialValue: null },
  );

  protected readonly filter = signal<RegionFilter>('all');

  protected readonly regions = computed(() => {
    const names = new Set<string>();
    for (const event of this.events() ?? []) {
      if (event.regionName) names.add(event.regionName);
    }
    return [...names].sort((a, b) => a.localeCompare(b, 'es'));
  });

  protected readonly hasInstitutional = computed(() => (this.events() ?? []).some((e) => !e.regionName));

  private readonly filtered = computed(() =>
    [...(this.events() ?? [])]
      .filter((event) => matchesRegion(event, this.filter()))
      .sort((a, b) => a.startAtUtc.localeCompare(b.startAtUtc)),
  );

  private readonly views = computed<EventView[]>(() => {
    const seenDays = new Set<string>();
    return this.filtered().map((event, index) => {
      const dayKey = event.startAtUtc.slice(0, 10);
      const date = utcDate(dayKey);
      const firstOfDay = !seenDays.has(dayKey);
      seenDays.add(dayKey);
      return {
        event,
        dayKey,
        anchorId: firstOfDay ? `evento-${dayKey}` : null,
        dayNumber: pad(date.getUTCDate()),
        monthLabel: date.toLocaleDateString('es-MX', { month: 'short', timeZone: 'UTC' }).replace('.', ''),
        weekdayLabel: date.toLocaleDateString('es-MX', { weekday: 'short', timeZone: 'UTC' }).replace('.', ''),
        isNext: index === 0,
      };
    });
  });

  protected readonly next = computed(() => this.views()[0] ?? null);

  protected readonly months = computed<MonthGroup[]>(() => {
    const groups = new Map<string, EventView[]>();
    for (const view of this.views()) {
      const key = view.dayKey.slice(0, 7);
      groups.set(key, [...(groups.get(key) ?? []), view]);
    }
    return [...groups.entries()].map(([key, events]) => {
      const label = utcDate(`${key}-01`).toLocaleDateString('es-MX', { month: 'long', year: 'numeric', timeZone: 'UTC' });
      return { key, label: label.charAt(0).toUpperCase() + label.slice(1), events };
    });
  });

  /** Months moved away from the default month (the next event's month, or the current month). */
  private readonly monthOffset = signal(0);

  private readonly visibleMonth = computed(() => {
    const base = this.next()?.dayKey ?? new Date().toISOString().slice(0, 10);
    const date = utcDate(`${base.slice(0, 7)}-01`);
    date.setUTCMonth(date.getUTCMonth() + this.monthOffset());
    return date;
  });

  protected readonly monthTitle = computed(() => {
    const label = this.visibleMonth().toLocaleDateString('es-MX', { month: 'long', year: 'numeric', timeZone: 'UTC' });
    return label.charAt(0).toUpperCase() + label.slice(1);
  });

  protected readonly miniDays = computed<MiniDay[]>(() => {
    const first = this.visibleMonth();
    const month = first.getUTCMonth();
    const eventDays = new Set(this.views().map((v) => v.dayKey));
    const nextKey = this.next()?.dayKey;
    const today = new Date();
    const todayKey = `${today.getFullYear()}-${pad(today.getMonth() + 1)}-${pad(today.getDate())}`;

    // Weeks start on Monday.
    const start = new Date(first);
    start.setUTCDate(1 - ((first.getUTCDay() + 6) % 7));
    const days: MiniDay[] = [];
    for (let i = 0; i < 42; i++) {
      const date = new Date(start);
      date.setUTCDate(start.getUTCDate() + i);
      if (i >= 35 && date.getUTCMonth() !== month) break;
      const key = date.toISOString().slice(0, 10);
      days.push({
        key,
        day: date.getUTCDate(),
        inMonth: date.getUTCMonth() === month,
        hasEvents: eventDays.has(key),
        isNext: key === nextKey,
        isToday: key === todayKey,
      });
    }
    return days;
  });

  protected isActive(filter: RegionFilter): boolean {
    const current = this.filter();
    if (typeof filter === 'string' || typeof current === 'string') return filter === current;
    return filter.region === current.region;
  }

  protected selectRegion(region: string): void {
    this.filter.set({ region });
  }

  protected moveMonth(delta: number): void {
    this.monthOffset.update((offset) => offset + delta);
  }

  protected goToDay(day: MiniDay): void {
    if (!day.hasEvents) return;
    this.document.getElementById(`evento-${day.key}`)?.scrollIntoView({ behavior: 'smooth', block: 'start' });
  }

  protected colorFor(regionName: string): string {
    return regionColor(regionName);
  }

  protected formatShort(isoDate: string): string {
    return new Date(isoDate).toLocaleDateString('es-MX', { day: '2-digit', month: 'short', timeZone: 'UTC' });
  }

  protected formatLong(dayKey: string): string {
    return utcDate(dayKey).toLocaleDateString('es-MX', { weekday: 'long', day: 'numeric', month: 'long', timeZone: 'UTC' });
  }
}
