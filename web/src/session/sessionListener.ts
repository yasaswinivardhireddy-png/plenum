import { createListenerMiddleware } from '@reduxjs/toolkit';
import { api } from '../api/api';
import type { AppDispatch } from '../app/store';
import { signedIn, signedOut } from './sessionSlice';
import { clearSession, loadSession } from './sessionStore';

// setTimeout fires at once when the delay does not fit in 32 bits.
const LONGEST_TIMEOUT = 2 ** 31 - 1;

const timeLeft = (expiresAt: string) => Date.parse(expiresAt) - Date.now();

/** The side effects of a session: it ends when the token expires, and nothing is left behind when it ends. */
export function createSessionListener() {
  const listener = createListenerMiddleware();

  listener.startListening({
    actionCreator: signedIn,
    effect: async ({ payload }, { condition, dispatch }) => {
      const endedEarlier = await condition(signedOut.match, Math.min(timeLeft(payload.expiresAt), LONGEST_TIMEOUT));
      if (!endedEarlier) dispatch(signedOut('expired'));
    },
  });

  listener.startListening({
    actionCreator: signedOut,
    effect: (_action, { dispatch }) => {
      clearSession();
      dispatch(api.util.resetApiState());
    },
  });

  return listener.middleware;
}

/** Continues the session of this browser tab after a page reload. */
export function restoreSession(dispatch: AppDispatch) {
  const session = loadSession();
  if (!session) return;
  const { user, expiresAt } = session;
  dispatch(timeLeft(expiresAt) > 0 ? signedIn({ user, expiresAt }) : signedOut('expired'));
}
