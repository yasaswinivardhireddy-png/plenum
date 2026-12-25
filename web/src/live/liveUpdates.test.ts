import { beforeEach, describe, expect, it, vi } from 'vitest';
import { api, refetchAll } from '../api/api';
import type { AlarmFilter } from '../api/merge';
import { createStore } from '../app/store';
import { selectConnection } from '../app/uiSlice';
import { fakeApi } from '../test/fakeApi';
import { FakeConnection } from '../test/fakeConnection';
import { makeAlarm, makePoint, makeZone, sites } from '../test/fixtures';
import { startLiveUpdates } from './liveUpdates';

const openAlarms: AlarmFilter = { state: 'open' };
const zones = [makeZone({ id: 1 }), makeZone({ id: 2 })];

/** A store with the zones and the open alarms on the screen, and a connected hub. */
async function setUp({ isServerUp = true } = {}) {
  const server = fakeApi({
    'GET /zones': zones,
    'GET /zones/1': zones[0],
    'GET /sites': sites,
    'GET /alarms': { items: [makeAlarm()], next: null },
  });
  const store = createStore();
  void store.dispatch(api.endpoints.getZones.initiate());
  void store.dispatch(api.endpoints.getZone.initiate(1));
  void store.dispatch(api.endpoints.getAlarms.initiate(openAlarms));

  const connection = new FakeConnection();
  connection.isServerUp = isServerUp;
  const stop = startLiveUpdates(store.dispatch, connection);
  await vi.advanceTimersByTimeAsync(100);

  return {
    server,
    store,
    connection,
    stop,
    zoneRequests: () => server.callsTo('GET /zones').length,
    status: () => selectConnection(store.getState()),
    zones: () => api.endpoints.getZones.select()(store.getState()).data ?? [],
    zone: () => api.endpoints.getZone.select(1)(store.getState()).data,
    alarms: () =>
      api.endpoints.getAlarms.select(openAlarms)(store.getState()).data?.pages.flatMap((page) => page.items) ?? [],
  };
}

beforeEach(() => {
  vi.useFakeTimers();
});

describe('live messages', () => {
  it('update the zone in the list and on its own page', async () => {
    const live = await setUp();
    const changed = makeZone({ id: 1, latest: makePoint({ zoneTemp: 26.4 }) });
    live.connection.send('zones', [changed]);

    expect(live.zones()[0]).toEqual(changed);
    expect(live.zone()).toEqual(changed);
  });

  it('keep the other zones as the same objects, so that their cards are not drawn again', async () => {
    const live = await setUp();
    const before = live.zones();
    live.connection.send('zones', [makeZone({ id: 1, openAlarms: 3 })]);
    expect(live.zones()[1]).toBe(before[1]);
  });

  it('add a zone that is new', async () => {
    const live = await setUp();
    live.connection.send('zones', [makeZone({ id: 3, name: 'New room' })]);
    expect(live.zones().map((zone) => zone.id)).toEqual([1, 2, 3]);
  });

  it('add a new alarm and remove a cleared one', async () => {
    const live = await setUp();
    live.connection.send('alarm', makeAlarm({ id: 8, raisedAt: '2026-03-02T09:30:00Z' }));
    expect(live.alarms().map((alarm) => alarm.id)).toEqual([8, 7]);

    live.connection.send('alarm', makeAlarm({ id: 7, clearedAt: '2026-03-02T09:40:00Z' }));
    expect(live.alarms().map((alarm) => alarm.id)).toEqual([8]);
  });
});

describe('live messages while the same data is being loaded', () => {
  it('are not lost when the answer is older than the message', async () => {
    const live = await setUp();
    const oldZones = Promise.withResolvers();
    const oldAlarms = Promise.withResolvers();
    live.server.routes['GET /zones'] = () => oldZones.promise;
    live.server.routes['GET /alarms'] = () => oldAlarms.promise;
    live.store.dispatch(refetchAll());

    const changed = makeZone({ id: 1, online: false });
    live.connection.send('zones', [changed]);
    live.connection.send('alarm', makeAlarm({ id: 8, raisedAt: '2026-03-02T09:30:00Z' }));
    oldZones.resolve(zones);
    oldAlarms.resolve({ items: [makeAlarm()], next: null });
    await vi.advanceTimersByTimeAsync(100);

    expect(live.zones()[0]).toEqual(changed);
    expect(live.alarms().map((alarm) => alarm.id)).toEqual([8, 7]);
  });
});

describe('connection', () => {
  it('does not poll while it is live', async () => {
    const live = await setUp();
    expect(live.status()).toBe('live');
    const requests = live.zoneRequests();
    await vi.advanceTimersByTimeAsync(60_000);
    expect(live.zoneRequests()).toBe(requests);
  });

  it('polls every 10 seconds while it is down, and stops when it is back', async () => {
    const live = await setUp();
    const requests = live.zoneRequests();

    live.connection.drop();
    expect(live.status()).toBe('reconnecting');
    for (const polls of [1, 2, 3]) {
      await vi.advanceTimersByTimeAsync(10_000);
      expect(live.zoneRequests()).toBe(requests + polls);
    }

    live.connection.isServerUp = true;
    await vi.advanceTimersByTimeAsync(10_000);
    expect(live.status()).toBe('live');
    const requestsAfterReconnect = live.zoneRequests();
    await vi.advanceTimersByTimeAsync(60_000);
    expect(live.zoneRequests()).toBe(requestsAfterReconnect);
  });

  it('loads everything again after a reconnect, because messages were missed', async () => {
    const live = await setUp();
    const requests = live.zoneRequests();
    live.connection.drop();
    live.connection.isServerUp = true;
    await vi.advanceTimersByTimeAsync(1_100); // the first retry comes after one second
    expect(live.status()).toBe('live');
    expect(live.zoneRequests()).toBe(requests + 1);
  });

  it('also polls and retries when the very first connection fails', async () => {
    const live = await setUp({ isServerUp: false });
    expect(live.status()).toBe('reconnecting');
    const requests = live.zoneRequests();
    await vi.advanceTimersByTimeAsync(10_000);
    expect(live.zoneRequests()).toBe(requests + 1);

    live.connection.isServerUp = true;
    await vi.advanceTimersByTimeAsync(10_000);
    expect(live.status()).toBe('live');
  });

  it('waits longer after every failed attempt', async () => {
    const live = await setUp();
    live.connection.drop();
    const attempts = live.connection.attempts;
    await vi.advanceTimersByTimeAsync(1_000);
    expect(live.connection.attempts).toBe(attempts + 1);
    await vi.advanceTimersByTimeAsync(1_900);
    expect(live.connection.attempts).toBe(attempts + 1);
    await vi.advanceTimersByTimeAsync(100);
    expect(live.connection.attempts).toBe(attempts + 2);
  });

  it('is closed after the sign-out and does not come back', async () => {
    const live = await setUp();
    const { attempts } = live.connection;
    const requests = live.zoneRequests();
    live.stop();
    live.connection.drop();
    await vi.advanceTimersByTimeAsync(60_000);

    expect(live.connection.isStopped).toBe(true);
    expect(live.connection.attempts).toBe(attempts);
    expect(live.zoneRequests()).toBe(requests);
  });
});
