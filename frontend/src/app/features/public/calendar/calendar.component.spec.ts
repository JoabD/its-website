import { CalendarEventDto } from '../../../api/schema';
import { matchesRegion, regionColor } from './calendar.component';

function event(regionName: string | null): CalendarEventDto {
  return {
    id: regionName ?? 'general',
    title: 'Evento',
    description: null,
    startAtUtc: '2026-12-15T16:00:00Z',
    endAtUtc: null,
    regionId: regionName,
    regionName,
  };
}

describe('public calendar region filter (ADR-036)', () => {
  it('"all" keeps every event', () => {
    expect(matchesRegion(event(null), 'all')).toBe(true);
    expect(matchesRegion(event('Norte'), 'all')).toBe(true);
  });

  it('"institutional" keeps only events without a region', () => {
    expect(matchesRegion(event(null), 'institutional')).toBe(true);
    expect(matchesRegion(event('Norte'), 'institutional')).toBe(false);
  });

  it('a region keeps only that region', () => {
    expect(matchesRegion(event('Norte'), { region: 'Norte' })).toBe(true);
    expect(matchesRegion(event('Sur'), { region: 'Norte' })).toBe(false);
    expect(matchesRegion(event(null), { region: 'Norte' })).toBe(false);
  });

  it('gives a region the same color every time', () => {
    expect(regionColor('Norte')).toBe(regionColor('Norte'));
    expect(regionColor('Norte')).toMatch(/^#[0-9a-f]{6}$/);
  });
});
