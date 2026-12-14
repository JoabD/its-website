/**
 * Full-name rule for the public admission form (RN-35, ADR-043). Mirrors
 * `PersonName.CreateFull` in Shekinah.Domain so the form and the API agree.
 */

/** One name word: letters (accents, ñ and ü included), optionally joined by a hyphen or an apostrophe. */
const WORD_PATTERN = /^\p{L}+(?:['’-]\p{L}+)*$/u;

/** Single-letter Spanish connectors allowed inside a full name ("Pérez y Gómez"). */
const SINGLE_LETTER_CONNECTORS = new Set(['y', 'e']);

export type FullNameIssue = 'required' | 'invalidCharacters' | 'incomplete';

export const FULL_NAME_MESSAGES: Readonly<Record<FullNameIssue, string>> = {
  required: 'Escribe tu nombre completo.',
  invalidCharacters: 'El nombre solo puede tener letras, espacios, guiones o apóstrofos.',
  incomplete: 'Escribe tu nombre completo: nombre(s) y apellido(s), sin abreviaturas (ej. Dulce María Pérez).',
};

/** Trims, collapses inner whitespace and composes accents (NFC), like the API does. */
export function normalizeFullName(value: string | null | undefined): string {
  return (value ?? '').normalize('NFC').trim().split(/\s+/).filter(Boolean).join(' ');
}

/** The first problem with a typed full name, or `null` when it is valid. */
export function fullNameIssue(value: string | null | undefined): FullNameIssue | null {
  const normalized = normalizeFullName(value);
  if (!normalized) return 'required';

  const words = normalized.split(' ');
  if (words.some((word) => !WORD_PATTERN.test(word))) return 'invalidCharacters';

  const nameWords = words.filter((word) => !SINGLE_LETTER_CONNECTORS.has(word.toLowerCase()));
  const letters = (word: string) => (word.match(/\p{L}/gu) ?? []).length;
  if (nameWords.length < 2 || nameWords.some((word) => letters(word) < 2) || normalized.length > 200) {
    return 'incomplete';
  }
  return null;
}
