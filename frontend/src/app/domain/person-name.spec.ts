import { FormControl } from '@angular/forms';
import { fullNameIssue, normalizeFullName } from './person-name';
import { fullNameValidator } from '../shared/forms/full-name.validator';

describe('fullNameIssue (RN-35)', () => {
  it('asks for the name when empty', () => {
    expect(['', '   ', null].map(fullNameIssue)).toEqual(['required', 'required', 'required']);
  });

  it('rejects a single name, initials and abbreviations', () => {
    const names = ['Dul', 'Dulce', ' Dulce ', 'Dulce P', 'J Pérez', 'Dulce y'];
    expect(names.map(fullNameIssue)).toEqual(names.map(() => 'incomplete'));
  });

  it('rejects digits, dots and symbols', () => {
    const names = ['Dulce P. Pérez', 'Dulce María 2', 'Dulce_Pérez Gómez', 'Dulce @Pérez'];
    expect(names.map(fullNameIssue)).toEqual(names.map(() => 'invalidCharacters'));
  });

  it('accepts full names with accents, ñ, ü, hyphens, apostrophes and connectors', () => {
    const names = ['Dulce Doe', 'José Ñúñez Güémez', "Ana-María O'Connor", 'María de la Luz Pérez y Gómez', 'Li Wu'];
    expect(names.map(fullNameIssue)).toEqual(names.map(() => null));
  });

  it('normalizes spaces', () => {
    expect(normalizeFullName('  Dulce   María  Pérez ')).toBe('Dulce María Pérez');
  });
});

describe('fullNameValidator', () => {
  it('maps each issue to its own error key', () => {
    expect(new FormControl('', fullNameValidator).errors).toEqual({ required: true });
    expect(new FormControl('Dul', fullNameValidator).errors).toEqual({ fullNameIncomplete: true });
    expect(new FormControl('Dul 3', fullNameValidator).errors).toEqual({ fullNameInvalidCharacters: true });
    expect(new FormControl('Dulce Doe', fullNameValidator).errors).toBeNull();
  });
});
