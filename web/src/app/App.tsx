import type { createBrowserRouter } from 'react-router';
import { RouterProvider } from 'react-router/dom';
import { selectUser } from '../session/sessionSlice';
import { SignInPage } from '../session/SignInPage';
import { useAppSelector } from './hooks';

/** The sign-in page takes the place of the requested page, so that the address is still right afterwards. */
export function App({ router }: { router: ReturnType<typeof createBrowserRouter> }) {
  const user = useAppSelector(selectUser);
  return user ? <RouterProvider router={router} /> : <SignInPage />;
}
