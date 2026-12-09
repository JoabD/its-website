import { formatGrade, parseGradeInput, termLabel, termUnit, truncatedAverage } from './grades';

describe('grades (ADR-021)', () => {
  it('RN-25: acepta un decimal con punto o coma y rechaza dos decimales', () => {
    expect(parseGradeInput('8.5')).toEqual({ kind: 'ok', captured: 8.5, stored: 8.5, adjusted: false });
    expect(parseGradeInput('8,5')).toEqual({ kind: 'ok', captured: 8.5, stored: 8.5, adjusted: false });
    expect(parseGradeInput('10')).toEqual({ kind: 'ok', captured: 10, stored: 10, adjusted: false });
    expect(parseGradeInput('8.55').kind).toBe('invalid');
    expect(parseGradeInput('10.5').kind).toBe('invalid');
    expect(parseGradeInput('abc').kind).toBe('invalid');
  });

  it('RN-25: menos de 7 se guarda como 7 y queda marcado como ajustado', () => {
    expect(parseGradeInput('5.5')).toEqual({ kind: 'ok', captured: 5.5, stored: 7, adjusted: true });
    expect(parseGradeInput('0')).toEqual({ kind: 'ok', captured: 0, stored: 7, adjusted: true });
  });

  it('celda vacía = sin cambio', () => {
    expect(parseGradeInput('')).toEqual({ kind: 'empty' });
    expect(parseGradeInput('   ')).toEqual({ kind: 'empty' });
    expect(parseGradeInput(null)).toEqual({ kind: 'empty' });
  });

  it('RN-28: el promedio se trunca a un decimal', () => {
    expect(truncatedAverage([8.5, 7])).toBe(7.7);
    expect(truncatedAverage([9.5, 9])).toBe(9.2);
    expect(truncatedAverage([7.1, 7.1, 7.1])).toBe(7.1);
    expect(truncatedAverage([])).toBeNull();
  });

  it('formatea siempre con un decimal y etiqueta el término según el plan', () => {
    expect(formatGrade(7)).toBe('7.0');
    expect(formatGrade(null)).toBe('—');
    expect(termLabel('Quarterly', 1)).toBe('Primer cuatrimestre');
    expect(termLabel('Semester', 6)).toBe('Sexto semestre');
    // ADR-026: la etiqueta sigue al plan, no a la modalidad (un Presencial de nuevo ingreso es Cuatrimestral).
    expect(termUnit('Quarterly')).toBe('Cuatrimestre');
    expect(termUnit('Semester')).toBe('Semestre');
  });
});
