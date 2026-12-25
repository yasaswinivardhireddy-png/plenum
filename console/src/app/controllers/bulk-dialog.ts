import { Component, computed, inject, input } from '@angular/core';
import { toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, ValidatorFn, Validators } from '@angular/forms';
import { Store } from '@ngrx/store';
import { map } from 'rxjs';
import { checkForm, fieldError, filled } from '../shared/form-errors';
import { Modal } from '../shared/modal';
import { ControllersPageActions } from './controllers.actions';
import { ControllerRow, ZoneDraft } from './controllers.models';

const hasPlaceholder: ValidatorFn = ({ value }) => (value.includes('{n}') ? null : { placeholder: true });

/** Asks for a floor and a name pattern, and shows the name of every zone before anything is saved. */
@Component({
  selector: 'app-bulk-dialog',
  imports: [Modal, ReactiveFormsModule],
  templateUrl: './bulk-dialog.html',
})
export class BulkDialog {
  private readonly store = inject(Store);

  readonly controllers = input.required<ControllerRow[]>();

  protected readonly fieldError = fieldError;
  // Not in the template, because Angular reads a brace there as part of its own syntax.
  protected readonly patternHint = '{n} becomes the number of the room.';
  protected readonly form = inject(NonNullableFormBuilder).group({
    floor: ['', [filled, Validators.maxLength(50)]],
    pattern: ['Room {n}', [filled, hasPlaceholder, Validators.maxLength(100)]],
    firstNumber: [1, [Validators.required, Validators.pattern(/^\d+$/)]],
  });

  private readonly values = toSignal(this.form.valueChanges.pipe(map(() => this.form.getRawValue())), {
    initialValue: this.form.getRawValue(),
  });

  protected readonly drafts = computed<ZoneDraft[]>(() => {
    const { floor, pattern, firstNumber } = this.values();
    return this.controllers().map((controller, index) => ({
      controller,
      zoneName: pattern.trim().replaceAll('{n}', String(firstNumber + index)),
      floor: floor.trim(),
    }));
  });

  protected save(element: HTMLFormElement, dialog: HTMLDialogElement) {
    if (!checkForm(this.form, element)) return;
    this.store.dispatch(ControllersPageActions.bulkAssignSubmitted({ drafts: this.drafts() }));
    dialog.close();
  }

  protected closed() {
    this.store.dispatch(ControllersPageActions.dialogClosed());
  }
}
