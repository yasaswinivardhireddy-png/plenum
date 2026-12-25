import { Session } from '../api/models';

// The dashboard uses the same key, so a user who is signed in there is also signed in here (same browser tab).
const KEY = 'plenum.session';

export function saveSession(session: Session) {
  sessionStorage.setItem(KEY, JSON.stringify(session));
}

export function readSession(): Session | null {
  const text = sessionStorage.getItem(KEY);
  return text ? (JSON.parse(text) as Session) : null;
}

export function clearSession() {
  sessionStorage.removeItem(KEY);
}
