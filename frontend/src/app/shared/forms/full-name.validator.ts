import { AbstractControl, ValidationErrors, ValidatorFn } from '@angular/forms';
import { fullNameIssue } from '../../domain/person-name';

/**
 * Reactive-forms validator for a full name (RN-35, ADR-043). Returns `{ required: true }`,
 * `{ fullNameInvalidCharacters: true }` or `{ fullNameIncomplete: true }`.
 */
export const fullNameValidator: ValidatorFn = (control: AbstractControl<string | null>): ValidationErrors | null => {
  const issue = fullNameIssue(control.value);
  switch (issue) {
    case null:
      return null;
    case 'required':
      return { required: true };
    case 'invalidCharacters':
      return { fullNameInvalidCharacters: true };
    case 'incomplete':
      return { fullNameIncomplete: true };
  }
};
