import { createFeature, createReducer, on } from '@ngrx/store';
import { User } from '../api/models';
import { SessionActions } from './session.actions';

export interface SessionState {
  user: User | null;
  signingIn: boolean;
  /** Tells the sign-in page to explain why it is shown. */
  expired: boolean;
  error: string | null;
}

const initialState: SessionState = { user: null, signingIn: false, expired: false, error: null };

export const sessionFeature = createFeature({
  name: 'session',
  reducer: createReducer(
    initialState,
    on(SessionActions.restored, SessionActions.signInSucceeded, (_state, { user }) => ({ ...initialState, user })),
    on(SessionActions.signInSubmitted, () => ({ ...initialState, signingIn: true })),
    on(SessionActions.signInFailed, (_state, { message }) => ({ ...initialState, error: message })),
    on(SessionActions.signedOut, (_state, { expired }) => ({ ...initialState, expired })),
  ),
});
