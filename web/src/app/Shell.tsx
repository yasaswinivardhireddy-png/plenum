import { useEffect, useRef } from 'react';
import { Link, NavLink, Outlet, ScrollRestoration, useLocation, useNavigate } from 'react-router';
import { useGetSitesQuery } from '../api/api';
import { LiveIndicator } from '../live/LiveIndicator';
import { createHubConnection } from '../live/hubConnection';
import { startLiveUpdates } from '../live/liveUpdates';
import { selectUser, signedOut } from '../session/sessionSlice';
import { Logo } from '../shared/icons';
import { useAppDispatch, useAppSelector } from './hooks';
import './Shell.scss';

/** The frame around every page for signed-in users. The live connection lasts as long as it is on the screen. */
export function Shell() {
  const dispatch = useAppDispatch();
  const navigate = useNavigate();
  const user = useAppSelector(selectUser);
  const { data: sites = [] } = useGetSitesQuery();
  const openAlarms = sites.reduce((sum, site) => sum + site.openAlarms, 0);

  useEffect(() => startLiveUpdates(dispatch, createHubConnection()), [dispatch]);

  // A new page starts at its content. Without this, the focus is lost together with the link that was clicked.
  const { pathname } = useLocation();
  const mainRef = useRef<HTMLElement>(null);
  const shownPath = useRef(pathname);
  useEffect(() => {
    if (shownPath.current !== pathname) mainRef.current?.focus({ preventScroll: true });
    shownPath.current = pathname;
  }, [pathname]);

  function handleSignOut() {
    void navigate('/');
    dispatch(signedOut('by-user'));
  }

  return (
    <>
      <a className="skip-link" href="#main">
        Skip to content
      </a>
      <header className="app-bar shell-bar">
        <Link className="navbar-brand shell-bar__brand" to="/">
          <Logo />
          Plenum
        </Link>
        <nav className="nav shell-bar__nav" aria-label="Main">
          <NavLink className="nav-link" to="/" end>
            Overview
          </NavLink>
          <NavLink className="nav-link" to="/alarms">
            Alarms
            {openAlarms > 0 && (
              <span className="shell-bar__count numeric">
                {openAlarms}
                <span className="visually-hidden"> open</span>
              </span>
            )}
          </NavLink>
        </nav>
        <LiveIndicator />
        <p className="shell-bar__user">
          <span>{user?.name}</span>
          <span>
            {user?.role}, {user?.tenantName}
          </span>
        </p>
        <button type="button" className="btn btn-sm btn-outline-light" onClick={handleSignOut}>
          Sign out
        </button>
      </header>
      <main id="main" className="page" ref={mainRef} tabIndex={-1}>
        <Outlet />
      </main>
      <ScrollRestoration />
    </>
  );
}
