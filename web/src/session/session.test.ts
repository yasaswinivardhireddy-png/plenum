import { describe, expect, it, vi } from 'vitest';
import { api } from '../api/api';
import { createStore } from '../app/store';
import { selectSiteId, siteChosen } from '../app/uiSlice';
import { fakeApi, problem } from '../test/fakeApi';
import { makeSession, makeZone } from '../test/fixtures';
import { restoreSession } from './sessionListener';
import { selectHasExpired, selectUser, signedOut } from './sessionSlice';
import { readToken, saveSession } from './sessionStore';

function storeWithSession(session = makeSession()) {
  saveSession(session);
  const store = createStore();
  restoreSession(store.dispatch);
  return store;
}

const inMinutes = (minutes: number) => new Date(Date.now() + minutes * 60_000).toISOString();

describe('session', () => {
  it('keeps the token in sessionStorage and nowhere else', async () => {
    fakeApi({ 'POST /auth/token': makeSession() });
    const store = createStore();
    await store.dispatch(api.endpoints.signIn.initiate({ email: 'olga@meridian.example', password: 'secret' }));

    expect(selectUser(store.getState())?.name).toBe('Olga Berg');
    expect(readToken()).toBe('token-1');
    expect(JSON.stringify(store.getState())).not.toContain('token-1');
    expect(localStorage).toHaveLength(0);
  });

  it('sends the token with every request', async () => {
    const server = fakeApi({ 'GET /zones': [] });
    await storeWithSession().dispatch(api.endpoints.getZones.initiate());
    expect(server.callsTo('GET /zones')[0]?.headers.get('Authorization')).toBe('Bearer token-1');
  });

  it('ends at the moment the token expires', async () => {
    vi.useFakeTimers();
    const store = storeWithSession(makeSession('Operator', { expiresAt: inMinutes(5) }));

    await vi.advanceTimersByTimeAsync(4 * 60_000);
    expect(selectUser(store.getState())).not.toBeNull();

    await vi.advanceTimersByTimeAsync(60_000);
    expect(selectUser(store.getState())).toBeNull();
    expect(selectHasExpired(store.getState())).toBe(true);
    expect(readToken()).toBeNull();
  });

  it('can be longer than the longest timeout of the browser', async () => {
    vi.useFakeTimers();
    const store = storeWithSession(makeSession('Operator', { expiresAt: inMinutes(60 * 24 * 30) }));
    await vi.advanceTimersByTimeAsync(60_000);
    expect(selectUser(store.getState())).not.toBeNull();
  });

  it('is not continued after a reload when it has expired', () => {
    const store = storeWithSession(makeSession('Operator', { expiresAt: inMinutes(-1) }));
    expect(selectUser(store.getState())).toBeNull();
    expect(selectHasExpired(store.getState())).toBe(true);
    expect(readToken()).toBeNull();
  });

  it('ends when the server answers 401', async () => {
    fakeApi({ 'GET /zones': problem(401, 'Sign in again.') });
    const store = storeWithSession();
    await store.dispatch(api.endpoints.getZones.initiate());
    expect(selectUser(store.getState())).toBeNull();
    expect(selectHasExpired(store.getState())).toBe(true);
  });

  it('is not ended by a late 401 that belongs to an older token', async () => {
    const answer = Promise.withResolvers<Response>();
    fakeApi({ 'GET /zones': () => answer.promise });
    const store = storeWithSession();
    const request = store.dispatch(api.endpoints.getZones.initiate());

    saveSession(makeSession('Operator', { token: 'token-2' }));
    answer.resolve(problem(401, 'Sign in again.'));
    await request;

    expect(selectUser(store.getState())).not.toBeNull();
    expect(readToken()).toBe('token-2');
  });

  it('leaves nothing behind for the next user', async () => {
    fakeApi({ 'GET /zones': [makeZone()] });
    const store = storeWithSession();
    await store.dispatch(api.endpoints.getZones.initiate());
    store.dispatch(siteChosen(1));

    store.dispatch(signedOut('by-user'));

    expect(api.endpoints.getZones.select()(store.getState()).data).toBeUndefined();
    expect(selectSiteId(store.getState())).toBeNull();
    expect(selectHasExpired(store.getState())).toBe(false);
    expect(readToken()).toBeNull();
  });
});
