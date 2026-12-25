import type { Session } from '../api/types';

// The token is kept here and nowhere else: not in the Redux store and not in localStorage. The browser drops it when
// the tab is closed.
const KEY = 'plenum.session';

export function saveSession(session: Session) {
  sessionStorage.setItem(KEY, JSON.stringify(session));
}

export function loadSession(): Session | null {
  const text = sessionStorage.getItem(KEY);
  return text ? (JSON.parse(text) as Session) : null;
}

export function clearSession() {
  sessionStorage.removeItem(KEY);
}

export function readToken(): string | null {
  return loadSession()?.token ?? null;
}
