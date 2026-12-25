import { createActionGroup, emptyProps, props } from '@ngrx/store';
import { Controller, Zone } from '../api/models';
import { ControllerFilter, ControllerRow, OpenDialog, ZoneDraft } from './controllers.models';

export const ControllersPageActions = createActionGroup({
  source: 'Controllers Page',
  events: {
    Opened: emptyProps(),
    Closed: emptyProps(),
    'Filter Changed': props<{ filter: Partial<ControllerFilter> }>(),
    'Selection Changed': props<{ controllerIds: string[]; selected: boolean }>(),
    'Dialog Opened': props<{ dialog: OpenDialog }>(),
    'Dialog Closed': emptyProps(),
    'Message Dismissed': props<{ controllerId: string }>(),
    'Assign Submitted': props<ZoneDraft>(),
    'Rename Submitted': props<ZoneDraft & { zoneId: number }>(),
    'Unassign Confirmed': props<{ controller: ControllerRow; zoneId: number }>(),
    'Bulk Assign Submitted': props<{ drafts: ZoneDraft[] }>(),
    'Bulk Retry Clicked': emptyProps(),
    'Bulk Closed': emptyProps(),
  },
});

export const ControllersApiActions = createActionGroup({
  source: 'Controllers API',
  events: {
    'Load Succeeded': props<{ controllers: Controller[] }>(),
    'Load Failed': props<{ message: string }>(),
    /** `zone` is null when the controller has been unassigned. */
    'Save Succeeded': props<{ controllerId: string; zone: Zone | null }>(),
    'Save Failed': props<{ controllerId: string; message: string }>(),
    'Bulk Save Succeeded': props<{ controllerId: string; zone: Zone }>(),
    'Bulk Save Failed': props<{ controllerId: string; message: string }>(),
  },
});
