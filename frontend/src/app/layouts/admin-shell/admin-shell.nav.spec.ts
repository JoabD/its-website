import { NAV_GROUPS, filterNavGroups } from './admin-shell.component';

describe('filterNavGroups (ADR-033)', () => {
  const labels = (groups: ReturnType<typeof filterNavGroups>) => groups.flatMap((g) => g.items.map((i) => i.label));

  it('hides the student menu while the student portal is off', () => {
    expect(labels(filterNavGroups(NAV_GROUPS, 'Student', [], false))).toEqual(
      expect.not.arrayContaining(['Mis materias', 'Mi Kardex', 'Mi información']),
    );
  });

  it('shows it again when the portal is turned back on', () => {
    expect(labels(filterNavGroups(NAV_GROUPS, 'Student', [], true))).toEqual(
      expect.arrayContaining(['Mis materias', 'Mi Kardex', 'Mi información']),
    );
  });

  it('leaves the staff menu untouched', () => {
    const off = labels(filterNavGroups(NAV_GROUPS, 'Administrator', [], false));
    const on = labels(filterNavGroups(NAV_GROUPS, 'Administrator', [], true));
    expect(off).toEqual(on);
    expect(off).toEqual(expect.arrayContaining(['Alumnos', 'Calificaciones', 'Usuarios']));
  });
});
