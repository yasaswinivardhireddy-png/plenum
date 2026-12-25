import { createSlice, type PayloadAction } from '@reduxjs/toolkit';
import { signedOut } from '../session/sessionSlice';

export type Layout = 'cards' | 'table';
export type ConnectionStatus = 'connecting' | 'live' | 'reconnecting';

interface UiState {
  /** Null shows all sites. */
  siteId: number | null;
  layout: Layout;
  connection: ConnectionStatus;
}

const initialState: UiState = { siteId: null, layout: 'cards', connection: 'connecting' };

export const uiSlice = createSlice({
  name: 'ui',
  initialState,
  reducers: {
    siteChosen: (state, { payload }: PayloadAction<number | null>) => {
      state.siteId = payload;
    },
    layoutChosen: (state, { payload }: PayloadAction<Layout>) => {
      state.layout = payload;
    },
    connectionChanged: (state, { payload }: PayloadAction<ConnectionStatus>) => {
      state.connection = payload;
    },
  },
  extraReducers: (builder) => {
    // The next user can belong to another tenant, where this site does not exist.
    builder.addCase(signedOut, (state) => {
      state.siteId = null;
    });
  },
  selectors: {
    selectSiteId: (state) => state.siteId,
    selectLayout: (state) => state.layout,
    selectConnection: (state) => state.connection,
  },
});

export const { siteChosen, layoutChosen, connectionChanged } = uiSlice.actions;
export const { selectSiteId, selectLayout, selectConnection } = uiSlice.selectors;
