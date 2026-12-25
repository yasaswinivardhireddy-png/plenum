import { configureStore, type ThunkAction, type UnknownAction } from '@reduxjs/toolkit';
import { api } from '../api/api';
import { createSessionListener } from '../session/sessionListener';
import { sessionSlice } from '../session/sessionSlice';
import { uiSlice } from './uiSlice';

export function createStore() {
  return configureStore({
    reducer: {
      session: sessionSlice.reducer,
      ui: uiSlice.reducer,
      [api.reducerPath]: api.reducer,
    },
    middleware: (defaults) => defaults().prepend(createSessionListener()).concat(api.middleware),
    devTools: import.meta.env.DEV,
  });
}

export type AppStore = ReturnType<typeof createStore>;
export type RootState = ReturnType<AppStore['getState']>;
export type AppDispatch = AppStore['dispatch'];
export type AppThunk = ThunkAction<void, RootState, unknown, UnknownAction>;
