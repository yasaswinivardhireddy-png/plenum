import { Component, OnDestroy, OnInit, inject } from '@angular/core';
import { Store, createSelector } from '@ngrx/store';
import { GatewayList } from '../gateways/gateway-list';
import { gatewaysFeature } from '../gateways/gateways.reducer';
import { BulkDialog } from './bulk-dialog';
import { BulkProgress } from './bulk-progress';
import { ControllerFilters } from './controller-filters';
import { ControllerTable } from './controller-table';
import { ControllersPageActions } from './controllers.actions';
import { controllersFeature } from './controllers.reducer';
import { selectBulkProgress } from './controllers.selectors';
import { UnassignDialog } from './unassign-dialog';
import { ZoneDialog } from './zone-dialog';

/** Both lists come from the same server, so one message about a problem is enough. */
const selectLoadError = createSelector(
  controllersFeature.selectError,
  gatewaysFeature.selectError,
  (controllersError, gatewaysError) => controllersError ?? gatewaysError,
);

@Component({
  selector: 'app-controllers-page',
  imports: [BulkDialog, BulkProgress, ControllerFilters, ControllerTable, GatewayList, UnassignDialog, ZoneDialog],
  templateUrl: './controllers-page.html',
})
export class ControllersPage implements OnInit, OnDestroy {
  private readonly store = inject(Store);

  protected readonly loaded = this.store.selectSignal(controllersFeature.selectLoaded);
  protected readonly loadError = this.store.selectSignal(selectLoadError);
  protected readonly bulkProgress = this.store.selectSignal(selectBulkProgress);
  protected readonly dialog = this.store.selectSignal(controllersFeature.selectDialog);

  ngOnInit() {
    this.store.dispatch(ControllersPageActions.opened());
  }

  ngOnDestroy() {
    this.store.dispatch(ControllersPageActions.closed());
  }
}
