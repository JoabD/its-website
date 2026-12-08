import { Modality, StudyPlan } from './models';

/**
 * Reglas de calificación del rediseño (ADR-021), del lado del cliente. Solo sirven para dar
 * retroalimentación inmediata en la captura — el backend vuelve a validar todo (RN-08).
 *
 * - RN-25: decimal 0.0–10.0 con máximo un decimal; menos de 7 se guarda como 7.
 * - RN-28: los promedios se truncan (no redondean) a un decimal.
 */
export const GRADE_FLOOR = 7;
export const GRADE_MAX = 10;

export type GradeParseResult =
  | { readonly kind: 'empty' }
  | { readonly kind: 'invalid'; readonly message: string }
  | { readonly kind: 'ok'; readonly captured: number; readonly stored: number; readonly adjusted: boolean };

/** Interpreta lo que el usuario teclea en una celda ("8.5", "8,5", "10", ""). */
export function parseGradeInput(raw: string | number | null | undefined): GradeParseResult {
  const text = raw === null || raw === undefined ? '' : String(raw).trim().replace(',', '.');
  if (text === '') return { kind: 'empty' };
  if (!/^\d{1,2}(\.\d+)?$/.test(text)) return { kind: 'invalid', message: 'Escribe un número de 0 a 10.' };

  const [, decimals = ''] = text.split('.');
  if (decimals.length > 1) return { kind: 'invalid', message: 'Máximo un decimal (por ejemplo 8.5).' };

  const value = Number(text);
  if (value < 0 || value > GRADE_MAX) return { kind: 'invalid', message: 'La calificación va de 0 a 10.' };

  const stored = Math.max(value, GRADE_FLOOR);
  return { kind: 'ok', captured: value, stored, adjusted: stored !== value };
}

/** "8.5", "7.0", "10.0" — siempre un decimal, como en boletas y Kardex. */
export function formatGrade(value: number | null | undefined): string {
  return value === null || value === undefined ? '—' : value.toFixed(1);
}

/** RN-28: promedio truncado a un decimal; null si no hay calificaciones. */
export function truncatedAverage(values: readonly number[]): number | null {
  if (values.length === 0) return null;
  const sum = values.reduce((acc, v) => acc + Math.round(v * 10), 0); // en décimas, sin error de coma flotante
  return Math.trunc(sum / values.length) / 10;
}

/** Modalidad ⇒ plan (ADR-021): Virtual = Cuatrimestral, Presencial = Semestral. Diplomado fuera de alcance. */
export function planForModality(modality: Modality): StudyPlan | null {
  if (modality === 'Online') return 'Quarterly';
  if (modality === 'Onsite') return 'Semester';
  return null;
}

export function termUnit(plan: StudyPlan | null): string {
  return plan === 'Semester' ? 'Semestre' : 'Cuatrimestre';
}

const ORDINALS = ['Primer', 'Segundo', 'Tercer', 'Cuarto', 'Quinto', 'Sexto'];

/** "Primer cuatrimestre", "Sexto semestre" — igual que AcademicLabels.Term del backend. */
export function termLabel(plan: StudyPlan | null, term: number): string {
  const ordinal = ORDINALS[term - 1];
  return ordinal ? `${ordinal} ${termUnit(plan).toLowerCase()}` : `${termUnit(plan)} ${term}`;
}

/** Descarga un Blob como archivo (PDF/Excel) — patrón compartido por boletas, Kardex y plantillas. */
export function downloadBlob(blob: Blob, fileName: string): void {
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = fileName;
  link.click();
  URL.revokeObjectURL(url);
}

/** Descarga un archivo que el backend devuelve en base64 dentro de un JSON (plantillas Excel). */
export function downloadBase64(contentBase64: string, fileName: string, contentType: string): void {
  const bytes = Uint8Array.from(atob(contentBase64), (c) => c.charCodeAt(0));
  downloadBlob(new Blob([bytes], { type: contentType }), fileName);
}
