import { Link, type RouteObject } from 'react-router';
import { OverviewPage } from '../overview/OverviewPage';
import { Loading } from '../shared/Loading';
import { usePageTitle } from '../shared/usePageTitle';
import { Shell } from './Shell';

export const routes: RouteObject[] = [
  {
    element: <Shell />,
    hydrateFallbackElement: <Loading text="Loading the page" />,
    children: [
      {
        errorElement: <PageFailed />,
        children: [
          { index: true, element: <OverviewPage /> },
          { path: 'zones/:id', lazy: async () => ({ Component: (await import('../zone/ZonePage')).ZonePage }) },
          { path: 'alarms', lazy: async () => ({ Component: (await import('../alarms/AlarmsPage')).AlarmsPage }) },
          { path: '*', element: <NotFound /> },
        ],
      },
    ],
  },
];

function NotFound() {
  usePageTitle('Page not found');
  return (
    <>
      <h1>Page not found</h1>
      <p>
        There is no page at this address. <Link to="/">Go to the overview</Link>
      </p>
    </>
  );
}

/** Shown when a page crashes, or when its code cannot be loaded because a new version was installed. */
function PageFailed() {
  usePageTitle('Page not loaded');
  return (
    <>
      <h1>This page could not be loaded</h1>
      <p>Reload it to get the current version. If that does not help, contact support.</p>
      <button type="button" className="btn btn-primary" onClick={() => window.location.reload()}>
        Reload
      </button>
    </>
  );
}
