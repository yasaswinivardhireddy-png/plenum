import { createSlice, type PayloadAction } from '@reduxjs/toolkit';
import type { Session, User } from '../api/types';

/** What the store knows about a session: everything except the token. */
export type SessionInfo = Omit<Session, 'token'>;

interface SessionState {
  user: User | null;
  /** True when the session ended by itself, so that the sign-in page can say why it is shown. */
  hasExpired: boolean;
}

const initialState: SessionState = { user: null, hasExpired: false };

export const sessionSlice = createSlice({
  name: 'session',
  initialState,
  reducers: {
    signedIn: (_state, { payload }: PayloadAction<SessionInfo>) => ({ user: payload.user, hasExpired: false }),
    signedOut: (_state, { payload }: PayloadAction<'by-user' | 'expired'>) => ({
      user: null,
      hasExpired: payload === 'expired',
    }),
  },
  selectors: {
    selectUser: (state) => state.user,
    selectHasExpired: (state) => state.hasExpired,
    selectCanOperate: (state) => state.user?.role === 'Operator' || state.user?.role === 'Admin',
  },
});

export const { signedIn, signedOut } = sessionSlice.actions;
export const { selectUser, selectHasExpired, selectCanOperate } = sessionSlice.selectors;
