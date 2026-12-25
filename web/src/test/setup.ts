import '@testing-library/jest-dom/vitest';
import { cleanup, configure } from '@testing-library/react';
import { afterEach, vi } from 'vitest';
import { FakeConnection } from './fakeConnection';

// No test talks to a real hub.
vi.mock('../live/hubConnection', () => ({ createHubConnection: () => new FakeConnection() }));

// The first test of a file also waits for the code of a lazy page, which takes a while on a busy machine.
configure({ asyncUtilTimeout: 5_000 });

afterEach(() => {
  cleanup();
  sessionStorage.clear();
  vi.useRealTimers();
});

// The parts of the browser that jsdom does not have.
globalThis.ResizeObserver = class {
  observe() {}
  unobserve() {}
  disconnect() {}
};

HTMLDialogElement.prototype.showModal = function () {
  this.open = true;
};

HTMLDialogElement.prototype.close = function () {
  this.open = false;
  this.dispatchEvent(new Event('close'));
};

window.scrollTo = () => {};
