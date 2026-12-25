import { Component, OnInit, inject, input } from '@angular/core';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { Store } from '@ngrx/store';
import { checkForm, fieldError, filled } from '../shared/form-errors';
import { Modal } from '../shared/modal';
import { ControllersPageActions } from './controllers.actions';
import { ControllerRow } from './controllers.models';

/** Assigns a controller to a new zone, or renames the zone it already has. */
@Component({
  selector: 'app-zone-dialog',
  imports: [Modal, ReactiveFormsModule],
  templateUrl: './zone-dialog.html',
})
export class ZoneDialog implements OnInit {
  private readonly store = inject(Store);

  readonly controller = input.required<ControllerRow>();

  protected readonly fieldError = fieldError;
  protected readonly form = inject(NonNullableFormBuilder).group({
    zoneName: ['', [filled, Validators.maxLength(100)]],
    floor: ['', [filled, Validators.maxLength(50)]],
  });

  ngOnInit() {
    // After a failed save, the form starts with what the user entered before.
    const { zoneName, floor } = this.controller().failed ?? this.controller();
    this.form.setValue({ zoneName: zoneName ?? '', floor: floor ?? '' });
  }

  protected save(element: HTMLFormElement, dialog: HTMLDialogElement) {
    if (!checkForm(this.form, element)) return;

    const controller = this.controller();
    const { zoneId } = controller;
    const draft = {
      controller,
      zoneName: this.form.controls.zoneName.value.trim(),
      floor: this.form.controls.floor.value.trim(),
    };
    this.store.dispatch(
      zoneId === null
        ? ControllersPageActions.assignSubmitted(draft)
        : ControllersPageActions.renameSubmitted({ ...draft, zoneId }),
    );
    dialog.close();
  }

  protected closed() {
    this.store.dispatch(ControllersPageActions.dialogClosed());
  }
}
