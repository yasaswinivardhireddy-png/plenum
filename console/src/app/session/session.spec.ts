import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideEffects } from '@ngrx/effects';
import { Store, provideState, provideStore } from '@ngrx/store';
import { PlenumApi } from '../api/plenum-api';
import { user } from '../testing/test-data';
import { authInterceptor } from './auth-interceptor';
import { restoreSession } from './restore-session';
import { readSession, saveSession } from './session-storage';
import { SessionActions } from './session.actions';
import * as sessionEffects from './session.effects';
import { sessionFeature } from './session.reducer';

const TOKEN = '/api/v1/auth/token';
const inOneHour = () => new Date(Date.now() + 3_600_000).toISOString();

describe('session', () => {
  let store: Store;
  let http: HttpTestingController;

  const state = () => store.selectSignal(sessionFeature.selectSessionState)();
  const signIn = () =>
    store.dispatch(SessionActions.signInSubmitted({ email: 'admin@meridian.example', password: 'x' }));

  beforeEach(() => {
    sessionStorage.clear();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([authInterceptor])),
        provideHttpClientTesting(),
        provideStore(),
        provideState(sessionFeature),
        provideEffects(sessionEffects),
      ],
    });
    store = TestBed.inject(Store);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  describe('sign in', () => {
    it('keeps the token in sessionStorage and only the user in the store', () => {
      signIn();
      const request = http.expectOne({ method: 'POST', url: TOKEN });
      expect(request.request.headers.has('Authorization')).toBe(false);
      request.flush({ token: 'secret', expiresAt: inOneHour(), user: user() });

      expect(state().user?.name).toBe('Ada Berg');
      expect(readSession()?.token).toBe('secret');
      expect(JSON.stringify(state())).not.toContain('secret');
    });

    it.each([
      [401, 'The email or the password is wrong.'],
      [429, 'Too many attempts. Try again in 5 minutes.'],
    ])('shows the explanation of the API for status %i', (status, detail) => {
      signIn();
      http.expectOne(TOKEN).flush({ detail }, { status, statusText: 'Error' });

      expect(state()).toEqual({ user: null, signingIn: false, expired: false, error: detail });
    });
  });

  describe('requests', () => {
    beforeEach(() => {
      saveSession({ token: 'secret', expiresAt: inOneHour(), user: user() });
      store.dispatch(SessionActions.restored({ user: user() }));
      TestBed.inject(PlenumApi)
        .getGateways()
        .subscribe({ error: () => undefined });
    });

    it('carry the token', () => {
      expect(http.expectOne('/api/v1/gateways').request.headers.get('Authorization')).toBe('Bearer secret');
    });

    it('end the session when the API answers with 401', () => {
      http.expectOne('/api/v1/gateways').flush(null, { status: 401, statusText: 'Unauthorized' });

      expect(state()).toMatchObject({ user: null, expired: true });
      expect(readSession()).toBeNull();
    });

    it('do not end the session for other errors', () => {
      http.expectOne('/api/v1/gateways').flush(null, { status: 403, statusText: 'Forbidden' });

      expect(state().user).not.toBeNull();
    });

    it('do not end a newer session when the answer to an old token is late', () => {
      saveSession({ token: 'newer', expiresAt: inOneHour(), user: user() });
      http.expectOne('/api/v1/gateways').flush(null, { status: 401, statusText: 'Unauthorized' });

      expect(state().user).not.toBeNull();
      expect(readSession()?.token).toBe('newer');
    });
  });

  describe('after a page reload', () => {
    const restore = () => TestBed.runInInjectionContext(restoreSession);

    it('continues the session of this tab', () => {
      saveSession({ token: 'secret', expiresAt: inOneHour(), user: user() });
      restore();

      expect(state().user?.name).toBe('Ada Berg');
    });

    it('asks for a new sign-in when the session is too old', () => {
      saveSession({ token: 'secret', expiresAt: '2026-01-01T00:00:00Z', user: user() });
      restore();

      expect(state()).toMatchObject({ user: null, expired: true });
      expect(readSession()).toBeNull();
    });
  });
});
