import { Component, inject, input } from '@angular/core';
import { Store } from '@ngrx/store';
import { Modal } from '../shared/modal';
import { ControllersPageActions } from './controllers.actions';
import { ControllerRow } from './controllers.models';

@Component({
  selector: 'app-unassign-dialog',
  imports: [Modal],
  templateUrl: './unassign-dialog.html',
})
export class UnassignDialog {
  private readonly store = inject(Store);

  readonly controller = input.required<ControllerRow>();

  protected confirm(dialog: HTMLDialogElement) {
    const controller = this.controller();
    const { zoneId } = controller;
    if (zoneId !== null) {
      this.store.dispatch(ControllersPageActions.unassignConfirmed({ controller, zoneId }));
    }
    dialog.close();
  }

  protected closed() {
    this.store.dispatch(ControllersPageActions.dialogClosed());
  }
}
