import type { HubConnection } from '@microsoft/signalr';
import { alarmChanged, refetchAll, zonesChanged } from '../api/api';
import type { Alarm, Zone } from '../api/types';
import type { AppDispatch } from '../app/store';
import { connectionChanged } from '../app/uiSlice';

const POLLING_INTERVAL = 10_000;
const RETRY_DELAYS = [1_000, 2_000, 5_000, 10_000];

/** The part of a SignalR connection that is used here. Tests pass a fake one. */
export type LiveConnection = Pick<HubConnection, 'on' | 'onclose' | 'start' | 'stop'>;

/**
 * Keeps the cached data up to date. While the hub is connected, its messages are written to the cache. While it is
 * not, everything on the screen is loaded again every 10 seconds.
 */
export function startLiveUpdates(dispatch: AppDispatch, connection: LiveConnection) {
  let isLive = false;
  let isStopped = false;
  let failedAttempts = 0;
  let retryTimer: ReturnType<typeof setTimeout> | undefined;

  const pollingTimer = setInterval(() => {
    if (!isLive) dispatch(refetchAll());
  }, POLLING_INTERVAL);

  // The same loop makes the first connection and every later one.
  async function connect() {
    try {
      await connection.start();
    } catch {
      connectLater();
      return;
    }
    isLive = true;
    failedAttempts = 0;
    dispatch(connectionChanged('live'));
    dispatch(refetchAll()); // Everything that changed before the connection was up has been missed.
  }

  function connectLater() {
    isLive = false;
    if (isStopped) return;
    dispatch(connectionChanged('reconnecting'));
    retryTimer = setTimeout(() => void connect(), RETRY_DELAYS[Math.min(failedAttempts, RETRY_DELAYS.length - 1)]);
    failedAttempts += 1;
  }

  connection.on('zones', (zones: Zone[]) => dispatch(zonesChanged(zones)));
  connection.on('alarm', (alarm: Alarm) => dispatch(alarmChanged(alarm)));
  connection.onclose(connectLater);

  dispatch(connectionChanged('connecting'));
  void connect();

  return function stop() {
    isStopped = true;
    clearInterval(pollingTimer);
    clearTimeout(retryTimer);
    void connection.stop();
  };
}
