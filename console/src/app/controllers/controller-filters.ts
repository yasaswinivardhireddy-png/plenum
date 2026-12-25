import { Component, inject } from '@angular/core';
import { Store } from '@ngrx/store';
import { ControllersPageActions } from './controllers.actions';
import { ControllerFilter } from './controllers.models';
import { controllersFeature } from './controllers.reducer';
import { selectCounts, selectSites } from './controllers.selectors';

@Component({
  selector: 'app-controller-filters',
  templateUrl: './controller-filters.html',
})
export class ControllerFilters {
  private readonly store = inject(Store);

  protected readonly filter = this.store.selectSignal(controllersFeature.selectFilter);
  protected readonly counts = this.store.selectSignal(selectCounts);
  protected readonly sites = this.store.selectSignal(selectSites);
  protected readonly statuses = [
    { value: 'all', label: 'All' },
    { value: 'unassigned', label: 'Unassigned' },
    { value: 'assigned', label: 'Assigned' },
  ] as const;

  protected change(filter: Partial<ControllerFilter>) {
    this.store.dispatch(ControllersPageActions.filterChanged({ filter }));
  }

  protected changeSite(value: string) {
    this.change({ siteId: value === '' ? null : Number(value) });
  }
}
