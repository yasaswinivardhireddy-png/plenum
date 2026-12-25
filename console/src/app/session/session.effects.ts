import { HttpErrorResponse } from '@angular/common/http';
import { inject } from '@angular/core';
import { Actions, createEffect, ofType } from '@ngrx/effects';
import { catchError, exhaustMap, map, of, tap } from 'rxjs';
import { errorMessage } from '../api/error-message';
import { PlenumApi } from '../api/plenum-api';
import { clearSession, saveSession } from './session-storage';
import { SessionActions } from './session.actions';

export const signIn = createEffect(
  (actions$ = inject(Actions), api = inject(PlenumApi)) =>
    actions$.pipe(
      ofType(SessionActions.signInSubmitted),
      exhaustMap(({ email, password }) =>
        api.signIn(email, password).pipe(
          // The token goes into sessionStorage only. It is never part of an action or of the store.
          tap(saveSession),
          map(({ user }) => SessionActions.signInSucceeded({ user })),
          catchError((error: HttpErrorResponse) => of(SessionActions.signInFailed({ message: errorMessage(error) }))),
        ),
      ),
    ),
  { functional: true },
);

export const forgetToken = createEffect(
  (actions$ = inject(Actions)) => actions$.pipe(ofType(SessionActions.signedOut), tap(clearSession)),
  { functional: true, dispatch: false },
);
