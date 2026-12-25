import type { LiveConnection } from '../live/liveUpdates';

/** A hub connection that is controlled by the test. */
export class FakeConnection implements LiveConnection {
  /** The connection that was created last, for tests that render the whole app. */
  static latest: FakeConnection;

  isServerUp = true;
  attempts = 0;
  isStopped = false;
  private readonly handlers = new Map<string, (payload: unknown) => void>();
  private handleClose = () => {};

  constructor() {
    FakeConnection.latest = this;
  }

  on = (message: string, handler: (payload: never) => void) => {
    this.handlers.set(message, handler as (payload: unknown) => void);
  };

  onclose = (callback: () => void) => {
    this.handleClose = callback;
  };

  start = () => {
    this.attempts += 1;
    return this.isServerUp ? Promise.resolve() : Promise.reject(new Error('The hub is down'));
  };

  stop = () => {
    this.isStopped = true;
    return Promise.resolve();
  };

  /** The server sends a message. */
  send(message: 'zones' | 'alarm', payload: unknown) {
    this.handlers.get(message)?.(payload);
  }

  /** The connection breaks, and the server cannot be reached until `isServerUp` is true again. */
  drop() {
    this.isServerUp = false;
    this.handleClose();
  }
}
