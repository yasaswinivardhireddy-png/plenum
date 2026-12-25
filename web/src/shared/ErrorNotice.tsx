import type { RequestError } from '../api/api';

/** What to tell the user about a failed request: the `detail` from the server, or our own words if there is none. */
export function errorText(error: RequestError): string {
  if ('status' in error) {
    if (error.status === 'FETCH_ERROR') return 'The server cannot be reached. Check your network, then try again.';
    if (error.status === 'TIMEOUT_ERROR') return 'The server did not answer in time. Try again.';
    const detail = (error.data as { detail?: unknown } | null | undefined)?.detail;
    if (typeof detail === 'string') return detail;
  }
  return 'Something went wrong on the server. Try again in a minute.';
}

export function ErrorNotice({ error, onRetry }: { error: RequestError; onRetry?: () => unknown }) {
  return (
    <div className="alert alert-danger d-flex flex-wrap align-items-center gap-3" role="alert">
      <span>{errorText(error)}</span>
      {onRetry && (
        <button type="button" className="btn btn-sm btn-outline-danger" onClick={onRetry}>
          Try again
        </button>
      )}
    </div>
  );
}
