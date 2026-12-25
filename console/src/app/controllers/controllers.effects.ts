import { HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { Actions, createEffect, ofType } from '@ngrx/effects';
import { Store } from '@ngrx/store';
import {
  catchError,
  concatMap,
  exhaustMap,
  from,
  map,
  mergeMap,
  of,
  startWith,
  switchMap,
  takeUntil,
  withLatestFrom,
} from 'rxjs';
import { assignErrorMessage, errorMessage } from '../api/error-message';
import { PlenumApi } from '../api/plenum-api';
import { SessionActions } from '../session/session.actions';
import { poll } from '../shared/poll';
import { ControllersApiActions, ControllersPageActions } from './controllers.actions';
import { selectWaitingBulkItems } from './controllers.selectors';

const RELOAD_AFTER_SAVE_MS = 1000;

export const pollControllers = createEffect(
  (actions$ = inject(Actions), api = inject(PlenumApi)) => {
    const load = () =>
      api.getControllers().pipe(
        map((controllers) => ControllersApiActions.loadSucceeded({ controllers })),
        catchError((error: HttpErrorResponse) =>
          of(ControllersApiActions.loadFailed({ message: errorMessage(error) })),
        ),
      );

    // Every finished save starts the polling again. This also cancels a request that is still on its way: its answer
    // could be older than the save and would undo the change on the screen for a moment.
    const restart$ = actions$.pipe(
      ofType(
        ControllersApiActions.saveSucceeded,
        ControllersApiActions.saveFailed,
        ControllersApiActions.bulkSaveSucceeded,
        ControllersApiActions.bulkSaveFailed,
      ),
      map(() => RELOAD_AFTER_SAVE_MS),
    );

    return actions$.pipe(
      ofType(ControllersPageActions.opened),
      switchMap(() =>
        restart$.pipe(
          startWith(0),
          switchMap((firstDelay) => poll(load, firstDelay)),
          takeUntil(actions$.pipe(ofType(ControllersPageActions.closed))),
        ),
      ),
    );
  },
  { functional: true },
);

// The three effects for a single change use mergeMap, because changes to different controllers do not depend on each
// other. The page accepts no second change for a controller while the first one is being saved.

export const assign = createEffect(
  (actions$ = inject(Actions), api = inject(PlenumApi)) =>
    actions$.pipe(
      ofType(ControllersPageActions.assignSubmitted),
      mergeMap(({ controller: { id, gatewayId, instance }, zoneName, floor }) =>
        api.createZone({ gatewayId, controller: instance, name: zoneName, floor }).pipe(
          map((zone) => ControllersApiActions.saveSucceeded({ controllerId: id, zone })),
          catchError((error: HttpErrorResponse) =>
            of(ControllersApiActions.saveFailed({ controllerId: id, message: assignErrorMessage(error) })),
          ),
        ),
      ),
    ),
  { functional: true },
);

export const rename = createEffect(
  (actions$ = inject(Actions), api = inject(PlenumApi)) =>
    actions$.pipe(
      ofType(ControllersPageActions.renameSubmitted),
      mergeMap(({ controller: { id }, zoneId, zoneName, floor }) =>
        api.updateZone(zoneId, { name: zoneName, floor }).pipe(
          map((zone) => ControllersApiActions.saveSucceeded({ controllerId: id, zone })),
          catchError((error: HttpErrorResponse) =>
            of(ControllersApiActions.saveFailed({ controllerId: id, message: errorMessage(error) })),
          ),
        ),
      ),
    ),
  { functional: true },
);

export const unassign = createEffect(
  (actions$ = inject(Actions), api = inject(PlenumApi)) =>
    actions$.pipe(
      ofType(ControllersPageActions.unassignConfirmed),
      mergeMap(({ controller: { id }, zoneId }) =>
        api.deleteZone(zoneId).pipe(
          map(() => ControllersApiActions.saveSucceeded({ controllerId: id, zone: null })),
          catchError((error: HttpErrorResponse) =>
            of(ControllersApiActions.saveFailed({ controllerId: id, message: errorMessage(error) })),
          ),
        ),
      ),
    ),
  { functional: true },
);

export const bulkAssign = createEffect(
  (actions$ = inject(Actions), api = inject(PlenumApi), store = inject(Store)) =>
    actions$.pipe(
      ofType(ControllersPageActions.bulkAssignSubmitted, ControllersPageActions.bulkRetryClicked),
      withLatestFrom(store.select(selectWaitingBulkItems)),
      exhaustMap(([, items]) =>
        from(items).pipe(
          // concatMap starts a save only after the one before has finished. A failed save does not stop the others.
          concatMap(({ controller: { id, gatewayId, instance }, zoneName, floor }) =>
            api.createZone({ gatewayId, controller: instance, name: zoneName, floor }).pipe(
              map((zone) => ControllersApiActions.bulkSaveSucceeded({ controllerId: id, zone })),
              catchError((error: HttpErrorResponse) =>
                of(ControllersApiActions.bulkSaveFailed({ controllerId: id, message: assignErrorMessage(error) })),
              ),
            ),
          ),
          takeUntil(actions$.pipe(ofType(SessionActions.signedOut))),
        ),
      ),
    ),
  { functional: true },
);
