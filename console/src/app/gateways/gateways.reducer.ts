import { createFeature, createReducer, on } from '@ngrx/store';
import { Gateway } from '../api/models';
import { SessionActions } from '../session/session.actions';
import { GatewaysApiActions } from './gateways.actions';

export interface GatewaysState {
  /** Null until the first answer has arrived. */
  gateways: Gateway[] | null;
  error: string | null;
}

const initialState: GatewaysState = { gateways: null, error: null };

export const gatewaysFeature = createFeature({
  name: 'gateways',
  reducer: createReducer(
    initialState,
    on(GatewaysApiActions.loadSucceeded, (_state, { gateways }) => ({ gateways, error: null })),
    on(GatewaysApiActions.loadFailed, (state, { message }) => ({ ...state, error: message })),
    on(SessionActions.signedOut, () => initialState),
  ),
});
