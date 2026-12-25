import { HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { Actions, createEffect, ofType } from '@ngrx/effects';
import { catchError, map, of, switchMap, takeUntil } from 'rxjs';
import { errorMessage } from '../api/error-message';
import { PlenumApi } from '../api/plenum-api';
import { ControllersPageActions } from '../controllers/controllers.actions';
import { poll } from '../shared/poll';
import { GatewaysApiActions } from './gateways.actions';

export const pollGateways = createEffect(
  (actions$ = inject(Actions), api = inject(PlenumApi)) => {
    const load = () =>
      api.getGateways().pipe(
        map((gateways) => GatewaysApiActions.loadSucceeded({ gateways })),
        catchError((error: HttpErrorResponse) => of(GatewaysApiActions.loadFailed({ message: errorMessage(error) }))),
      );

    return actions$.pipe(
      ofType(ControllersPageActions.opened),
      switchMap(() => poll(load).pipe(takeUntil(actions$.pipe(ofType(ControllersPageActions.closed))))),
    );
  },
  { functional: true },
);
