import type { SubmitEvent } from 'react';
import { useSignInMutation } from '../api/api';
import { useAppSelector } from '../app/hooks';
import { ActionButton } from '../shared/ActionButton';
import { ErrorNotice } from '../shared/ErrorNotice';
import { Logo } from '../shared/icons';
import { usePageTitle } from '../shared/usePageTitle';
import { selectHasExpired } from './sessionSlice';
import './SignInPage.scss';

export function SignInPage() {
  usePageTitle('Sign in');
  const hasExpired = useAppSelector(selectHasExpired);
  const [signIn, { isLoading, error }] = useSignInMutation();

  function handleSubmit(event: SubmitEvent<HTMLFormElement>) {
    event.preventDefault();
    if (isLoading) return;
    const form = Object.fromEntries(new FormData(event.currentTarget)) as { email: string; password: string };
    void signIn({ email: form.email.trim(), password: form.password });
  }

  return (
    <div className="sign-in">
      <header className="sign-in__brand">
        <p className="sign-in__name">
          <Logo />
          Plenum
        </p>
        <p className="sign-in__claim">Room temperature, airflow and alarms for all your buildings.</p>
        {/* A temperature that settles inside its setpoint range. */}
        <svg className="sign-in__picture" viewBox="0 0 600 300" preserveAspectRatio="none" aria-hidden="true">
          <rect y="110" width="600" height="80" fill="#0f766e" opacity="0.35" />
          <path
            d="M0 285C70 285 90 60 170 60S260 185 330 185 420 130 480 135 560 155 600 150"
            fill="none"
            stroke="#6fb3ff"
            strokeWidth="3"
            vectorEffect="non-scaling-stroke"
          />
        </svg>
      </header>

      <main className="sign-in__main">
        <form className="sign-in__form" onSubmit={handleSubmit}>
          <h1>Sign in</h1>
          {hasExpired && !error && (
            <p className="alert alert-info" role="status">
              Your session has ended. Sign in again to continue.
            </p>
          )}
          {error && <ErrorNotice error={error} />}

          <label className="form-label" htmlFor="email">
            Email
          </label>
          <input className="form-control" id="email" name="email" type="email" autoComplete="username" required />

          <label className="form-label" htmlFor="password">
            Password
          </label>
          <input
            className="form-control"
            id="password"
            name="password"
            type="password"
            autoComplete="current-password"
            required
          />

          <ActionButton type="submit" className="btn btn-primary" busyText={isLoading && 'Signing in…'}>
            Sign in
          </ActionButton>
        </form>
      </main>
    </div>
  );
}
