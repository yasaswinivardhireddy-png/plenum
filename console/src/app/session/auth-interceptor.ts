import { HttpErrorResponse, HttpInterceptorFn } from '@angular/common/http';
import { inject } from '@angular/core';
import { Store } from '@ngrx/store';
import { tap } from 'rxjs';
import { readSession } from './session-storage';
import { SessionActions } from './session.actions';

/** Adds the token to every request and ends the session when the API no longer accepts the token. */
export const authInterceptor: HttpInterceptorFn = (request, next) => {
  const store = inject(Store);
  const token = readSession()?.token;
  // Only the sign-in request has no token. Its 401 means a wrong password, not an expired session.
  if (!token) return next(request);

  return next(request.clone({ setHeaders: { Authorization: `Bearer ${token}` } })).pipe(
    tap({
      error: (error: HttpErrorResponse) => {
        // A late answer to an old token must not end the session that has replaced it.
        if (error.status === 401 && token === readSession()?.token) {
          store.dispatch(SessionActions.signedOut({ expired: true }));
        }
      },
    }),
  );
};
