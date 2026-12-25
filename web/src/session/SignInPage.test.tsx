import { screen } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import type { signedOut } from './sessionSlice';
import { fakeApi, problem } from '../test/fakeApi';
import { makeSession, makeZone, sites } from '../test/fixtures';
import { renderApp } from '../test/renderApp';

type EndReason = ReturnType<typeof signedOut>['payload'];

async function submit(user: ReturnType<typeof renderApp>['user'], password = 'secret') {
  await user.type(screen.getByLabelText('Email'), ' olga@meridian.example ');
  await user.type(screen.getByLabelText('Password'), password);
  await user.click(screen.getByRole('button', { name: 'Sign in' }));
}

describe('sign-in page', () => {
  it('opens the page that was asked for', async () => {
    const server = fakeApi({
      'POST /auth/token': makeSession(),
      'GET /zones/1': makeZone({ name: 'Room 1' }),
      'GET /zones/1/telemetry': [],
      'GET /alarms': { items: [], next: null },
      'GET /sites': sites,
    });
    const { user } = renderApp('/zones/1', null);
    await submit(user);

    expect(await screen.findByRole('heading', { name: /Room 1/ })).toBeVisible();
    expect(server.callsTo('POST /auth/token')[0]?.body).toEqual({ email: 'olga@meridian.example', password: 'secret' });
  });

  it.each([
    [401, 'The email or the password is wrong.'],
    [429, 'Too many attempts. Wait 5 minutes, then try again.'],
  ])('shows what the server says about a %s', async (status, detail) => {
    fakeApi({ 'POST /auth/token': problem(status, detail) });
    const { user } = renderApp('/', null);
    await submit(user, 'wrong');

    expect(await screen.findByRole('alert')).toHaveTextContent(detail);
    expect(screen.queryByText(/session has ended/)).not.toBeInTheDocument();
  });

  it.each<[EndReason, boolean]>([
    ['expired', true],
    ['by-user', false],
  ])('after a session that ended "%s", explains it: %s', async (reason, isExplained) => {
    const { signedOut: endSession } = await import('./sessionSlice');
    fakeApi({ 'GET /zones': [], 'GET /sites': sites });
    const { store } = renderApp('/');
    await screen.findByRole('heading', { name: 'Overview' });
    store.dispatch(endSession(reason));

    expect(await screen.findByRole('heading', { name: 'Sign in' })).toBeVisible();
    expect(screen.queryByText('Your session has ended. Sign in again to continue.') !== null).toBe(isExplained);
  });
});
