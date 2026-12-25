import { EntityState, createEntityAdapter } from '@ngrx/entity';
import { createFeature, createReducer, on } from '@ngrx/store';
import { Controller, Zone } from '../api/models';
import { SessionActions } from '../session/session.actions';
import { ControllersApiActions, ControllersPageActions } from './controllers.actions';
import {
  Assignment,
  BulkItem,
  ControllerFilter,
  ControllerRow,
  OpenDialog,
  ZoneDraft,
  controllerId,
  isAssigned,
} from './controllers.models';

export interface ControllersState extends EntityState<ControllerRow> {
  loaded: boolean;
  error: string | null;
  filter: ControllerFilter;
  dialog: OpenDialog | null;
  /** The controllers of the last bulk assignment, in the order in which they are saved. */
  bulk: BulkItem[];
  /** The controller that was saved last. The page announces it. */
  lastSaved: ControllerRow | null;
}

// Numeric, so that VAV-2 comes before VAV-10.
const compareText = new Intl.Collator('en', { numeric: true }).compare;

export const adapter = createEntityAdapter<ControllerRow>({
  sortComparer: (a, b) => compareText(a.siteName, b.siteName) || compareText(a.name, b.name) || compareText(a.id, b.id),
});

const initialState: ControllersState = adapter.getInitialState({
  loaded: false,
  error: null,
  filter: { search: '', status: 'all', siteId: null },
  dialog: null,
  bulk: [],
  lastSaved: null,
});

const UNASSIGNED: Assignment = { zoneId: null, zoneName: null, floor: null };

function assignmentOf({ zoneId, zoneName, floor }: Assignment): Assignment {
  return { zoneId, zoneName, floor };
}

/** Takes over new data from the API. A change that is still being saved stays on the screen. */
function refresh(row: ControllerRow | undefined, latest: Controller): ControllerRow {
  if (row?.rollback) {
    return { ...row, ...latest, ...assignmentOf(row), rollback: assignmentOf(latest) };
  }
  return {
    ...latest,
    id: controllerId(latest),
    selected: row?.selected === true && !isAssigned(latest),
    rollback: null,
    failed: row?.failed ?? null,
  };
}

/** Shows a change before the API has confirmed it. */
function showChange(state: ControllersState, id: string, change: Partial<Assignment>): ControllersState {
  const row = state.entities[id];
  if (!row) return state;
  const changes = { ...change, selected: false, rollback: assignmentOf(row), failed: null };
  return adapter.updateOne({ id, changes }, state);
}

function confirmChange(state: ControllersState, id: string, zone: Zone | null): ControllersState {
  const assignment = zone ? { zoneId: zone.id, zoneName: zone.name, floor: zone.floor } : UNASSIGNED;
  return adapter.updateOne({ id, changes: { ...assignment, rollback: null } }, state);
}

function undoChange(state: ControllersState, id: string, message: string | null): ControllersState {
  const row = state.entities[id];
  if (!row?.rollback) return state;
  const failed = message === null ? null : { message, zoneName: row.zoneName, floor: row.floor };
  return adapter.updateOne({ id, changes: { ...row.rollback, rollback: null, failed } }, state);
}

function startBulk(state: ControllersState, drafts: ZoneDraft[]): ControllersState {
  return drafts.reduce(
    (result, { controller, zoneName, floor }) => showChange(result, controller.id, { zoneName, floor }),
    state,
  );
}

function updateBulkItem(state: ControllersState, id: string, changes: Partial<BulkItem>): ControllersState {
  return { ...state, bulk: state.bulk.map((item) => (item.controller.id === id ? { ...item, ...changes } : item)) };
}

const waiting = (draft: ZoneDraft): BulkItem => ({ ...draft, status: 'waiting', message: null });

export const controllersFeature = createFeature({
  name: 'controllers',
  reducer: createReducer(
    initialState,

    on(ControllersApiActions.loadSucceeded, (state, { controllers }) =>
      adapter.setAll(
        controllers.map((latest) => refresh(state.entities[controllerId(latest)], latest)),
        { ...state, loaded: true, error: null },
      ),
    ),
    on(ControllersApiActions.loadFailed, (state, { message }) => ({ ...state, error: message })),

    on(ControllersPageActions.filterChanged, (state, { filter }) => ({
      ...state,
      filter: { ...state.filter, ...filter },
    })),
    on(ControllersPageActions.selectionChanged, (state, { controllerIds, selected }) =>
      adapter.updateMany(
        controllerIds.map((id) => ({ id, changes: { selected } })),
        state,
      ),
    ),
    on(ControllersPageActions.dialogOpened, (state, { dialog }) => ({ ...state, dialog })),
    on(ControllersPageActions.dialogClosed, (state) => ({ ...state, dialog: null })),
    on(ControllersPageActions.messageDismissed, (state, { controllerId }) =>
      adapter.updateOne({ id: controllerId, changes: { failed: null } }, state),
    ),

    on(
      ControllersPageActions.assignSubmitted,
      ControllersPageActions.renameSubmitted,
      (state, { controller, zoneName, floor }) => showChange(state, controller.id, { zoneName, floor }),
    ),
    on(ControllersPageActions.unassignConfirmed, (state, { controller }) =>
      showChange(state, controller.id, UNASSIGNED),
    ),
    on(ControllersApiActions.saveSucceeded, (state, { controllerId, zone }) => {
      const saved = confirmChange(state, controllerId, zone);
      const lastSaved = saved.entities[controllerId] ?? null;
      // The user can also assign a controller from the list of bulk failures with its own button.
      return { ...(zone ? updateBulkItem(saved, controllerId, { status: 'saved' }) : saved), lastSaved };
    }),
    on(ControllersApiActions.saveFailed, (state, { controllerId, message }) =>
      undoChange(state, controllerId, message),
    ),

    on(ControllersPageActions.bulkAssignSubmitted, (state, { drafts }) =>
      startBulk({ ...state, bulk: drafts.map(waiting) }, drafts),
    ),
    on(ControllersPageActions.bulkRetryClicked, (state) => {
      const bulk = state.bulk.map((item) => (item.status === 'failed' ? waiting(item) : item));
      return startBulk(
        { ...state, bulk },
        bulk.filter((item) => item.status === 'waiting'),
      );
    }),
    on(ControllersPageActions.bulkClosed, (state) => ({ ...state, bulk: [] })),
    on(ControllersApiActions.bulkSaveSucceeded, (state, { controllerId, zone }) =>
      updateBulkItem(confirmChange(state, controllerId, zone), controllerId, { status: 'saved' }),
    ),
    // The bulk assignment lists its own failures, so the row does not repeat the message.
    on(ControllersApiActions.bulkSaveFailed, (state, { controllerId, message }) =>
      updateBulkItem(undoChange(state, controllerId, null), controllerId, { status: 'failed', message }),
    ),

    on(SessionActions.signedOut, () => initialState),
  ),
});
