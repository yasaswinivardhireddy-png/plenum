import { provideHttpClient } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideEffects } from '@ngrx/effects';
import { Store, provideState, provideStore } from '@ngrx/store';
import { Gateway } from '../api/models';
import { ControllersPageActions } from '../controllers/controllers.actions';
import { SessionActions } from '../session/session.actions';
import { render } from '../testing/render';
import { GatewayList } from './gateway-list';
import { GatewaysApiActions } from './gateways.actions';
import * as gatewaysEffects from './gateways.effects';
import { gatewaysFeature } from './gateways.reducer';

const URL = '/api/v1/gateways';
const online: Gateway = {
  id: 'gw-1',
  siteId: 1,
  siteName: 'Harbour House',
  online: true,
  lastSeen: '2026-01-15T08:30:00Z',
  controllers: 12,
};
const neverSeen: Gateway = { ...online, id: 'gw-2', online: false, lastSeen: null };

describe('gateways', () => {
  it('are loaded every 5 seconds until the page is closed', () => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(),
        provideHttpClientTesting(),
        provideStore(),
        provideState(gatewaysFeature),
        provideEffects(gatewaysEffects),
      ],
    });
    const store = TestBed.inject(Store);
    const http = TestBed.inject(HttpTestingController);
    const state = store.selectSignal(gatewaysFeature.selectGatewaysState);

    store.dispatch(ControllersPageActions.opened());
    vi.advanceTimersByTime(0);
    http.expectOne(URL).flush([online]);
    expect(state()).toEqual({ gateways: [online], error: null });

    vi.advanceTimersByTime(5000);
    http.expectOne(URL).flush({ detail: 'The database is not available.' }, { status: 500, statusText: 'Error' });
    expect(state()).toEqual({ gateways: [online], error: 'The database is not available.' });

    store.dispatch(ControllersPageActions.closed());
    vi.advanceTimersByTime(60_000);
    http.verify();
    vi.useRealTimers();
  });

  it('show their state as a text, not only as a colour', async () => {
    const page = await render(GatewayList, {
      actions: [GatewaysApiActions.loadSucceeded({ gateways: [online, neverSeen] })],
    });
    const [first, second] = [...page.root.querySelectorAll('li')].map((item) => item.textContent);

    expect(first).toContain('Online');
    expect(first).toContain('Harbour House, controllers found: 12');
    expect(second).toContain('Offline');
    expect(second).toContain('Last contact: never');
  });

  it('are forgotten on sign-out', async () => {
    const page = await render(GatewayList, {
      actions: [GatewaysApiActions.loadSucceeded({ gateways: [online] }), SessionActions.signedOut({ expired: false })],
    });

    expect(page.text()).not.toContain('gw-1');
  });
});
