import { StrictMode } from 'react';
import { createRoot } from 'react-dom/client';
import { Provider } from 'react-redux';
import { createBrowserRouter } from 'react-router';
import './styles.scss';
import { App } from './app/App';
import { routes } from './app/routes';
import { createStore } from './app/store';
import { restoreSession } from './session/sessionListener';

const store = createStore();
restoreSession(store.dispatch);

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <Provider store={store}>
      <App router={createBrowserRouter(routes)} />
    </Provider>
  </StrictMode>,
);
