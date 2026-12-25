import { DatePipe } from '@angular/common';
import { Component, computed, inject } from '@angular/core';
import { Store } from '@ngrx/store';
import { ControllersPageActions } from './controllers.actions';
import { ControllerRow, isSelectable } from './controllers.models';
import { controllersFeature } from './controllers.reducer';
import { selectBulkProgress, selectSelected, selectTotal, selectVisible } from './controllers.selectors';

@Component({
  selector: 'app-controller-table',
  imports: [DatePipe],
  templateUrl: './controller-table.html',
})
export class ControllerTable {
  private readonly store = inject(Store);

  protected readonly rows = this.store.selectSignal(selectVisible);
  protected readonly total = this.store.selectSignal(selectTotal);
  protected readonly selected = this.store.selectSignal(selectSelected);
  protected readonly lastSaved = this.store.selectSignal(controllersFeature.selectLastSaved);
  protected readonly bulkProgress = this.store.selectSignal(selectBulkProgress);
  protected readonly isSelectable = isSelectable;
  protected readonly selectable = computed(() => this.rows().filter(isSelectable));

  protected select(rows: ControllerRow[], selected: boolean) {
    const controllerIds = rows.map((row) => row.id);
    this.store.dispatch(ControllersPageActions.selectionChanged({ controllerIds, selected }));
  }

  protected openDialog(kind: 'zone' | 'unassign', controller: ControllerRow) {
    // While a change is being saved, the buttons only look disabled, because a disabled button would lose the focus.
    if (controller.rollback !== null) return;
    this.store.dispatch(ControllersPageActions.dialogOpened({ dialog: { kind, controller } }));
  }

  protected openBulkDialog() {
    this.store.dispatch(
      ControllersPageActions.dialogOpened({ dialog: { kind: 'bulk', controllers: this.selected() } }),
    );
  }

  protected dismissMessage(row: ControllerRow) {
    this.store.dispatch(ControllersPageActions.messageDismissed({ controllerId: row.id }));
  }
}
