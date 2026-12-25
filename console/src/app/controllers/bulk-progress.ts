import { Component, ElementRef, afterRenderEffect, computed, inject, input, viewChild } from '@angular/core';
import { Store } from '@ngrx/store';
import { ControllersPageActions } from './controllers.actions';
import { BulkItem } from './controllers.models';

@Component({
  selector: 'app-bulk-progress',
  templateUrl: './bulk-progress.html',
})
export class BulkProgress {
  private readonly store = inject(Store);
  private readonly heading = viewChild.required<ElementRef<HTMLElement>>('heading');

  readonly progress = input.required<{ total: number; saved: number; failed: BulkItem[]; running: boolean }>();

  private readonly running = computed(() => this.progress().running);

  constructor() {
    // The button that starts the run is at the end of the list, so take the user to the progress.
    afterRenderEffect(() => {
      if (this.running()) this.heading().nativeElement.focus();
    });
  }

  protected retry() {
    this.store.dispatch(ControllersPageActions.bulkRetryClicked());
  }

  protected close() {
    this.store.dispatch(ControllersPageActions.bulkClosed());
  }
}
