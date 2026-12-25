import { render } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { Provider } from 'react-redux';
import { createMemoryRouter } from 'react-router';
import type { Session } from '../api/types';
import { App } from '../app/App';
import { routes } from '../app/routes';
import { createStore } from '../app/store';
import { restoreSession } from '../session/sessionListener';
import { saveSession } from '../session/sessionStore';
import { makeSession } from './fixtures';

/** Renders the whole app at an address, like after a page reload. Without a session it shows the sign-in page. */
export function renderApp(path: string, session: Session | null = makeSession()) {
  if (session) saveSession(session);
  const store = createStore();
  restoreSession(store.dispatch);
  const router = createMemoryRouter(routes, { initialEntries: [path] });
  render(
    <Provider store={store}>
      <App router={router} />
    </Provider>,
  );
  return { store, router, user: userEvent.setup() };
}
