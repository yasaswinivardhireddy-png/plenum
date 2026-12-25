import { Observable, exhaustMap, timer } from 'rxjs';

const POLL_INTERVAL_MS = 5000;

/** Repeats a request every 5 seconds. While an answer is still missing, no second request is sent. */
export function poll<T>(request: () => Observable<T>, firstDelayMs = 0): Observable<T> {
  return timer(firstDelayMs, POLL_INTERVAL_MS).pipe(exhaustMap(request));
}
