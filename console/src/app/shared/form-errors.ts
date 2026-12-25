import { AbstractControl, FormGroup, ValidatorFn } from '@angular/forms';

/** Like Validators.required, but spaces alone do not count as a value. */
export const filled: ValidatorFn = ({ value }) => (value.trim() ? null : { required: true });

/** The text for a wrong value. It appears only after the user has left the field. */
export function fieldError(control: AbstractControl): string {
  if (control.valid || !control.touched) return '';
  if (control.hasError('required')) return 'Fill in this field.';
  if (control.hasError('email')) return 'Enter an email address, for example name@company.com.';
  if (control.hasError('maxlength')) {
    return `Use at most ${control.getError('maxlength').requiredLength} characters.`;
  }
  if (control.hasError('placeholder')) return 'Write {n} where the number belongs, for example Room {n}.';
  return 'Enter a whole number, for example 1.';
}

/** Shows all errors and moves the focus to the first wrong field. Returns true if the form can be saved. */
export function checkForm(form: FormGroup, element: HTMLFormElement): boolean {
  form.markAllAsTouched();
  element.querySelector<HTMLElement>('input.ng-invalid')?.focus();
  return form.valid;
}
