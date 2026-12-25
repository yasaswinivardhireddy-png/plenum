import { inject } from '@angular/core';
import { Store } from '@ngrx/store';
import { readSession } from './session-storage';
import { SessionActions } from './session.actions';

/** Continues the session of this browser tab after a page reload. */
export function restoreSession() {
  const store = inject(Store);
  const session = readSession();
  if (!session) return;

  const isValid = Date.parse(session.expiresAt) > Date.now();
  store.dispatch(
    isValid ? SessionActions.restored({ user: session.user }) : SessionActions.signedOut({ expired: true }),
  );
}
