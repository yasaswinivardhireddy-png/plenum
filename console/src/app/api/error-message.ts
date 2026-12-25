import { HttpErrorResponse } from '@angular/common/http';

/** The API explains every error in the `detail` field of a problem+json body (RFC 9457). */
function problemDetail(error: HttpErrorResponse): string | null {
  const detail: unknown = error.error?.detail;
  return typeof detail === 'string' && detail !== '' ? detail : null;
}

export function errorMessage(error: HttpErrorResponse): string {
  if (error.status === 0) return 'The server did not answer. Check your connection.';
  return problemDetail(error) ?? `The server reported an error (${error.status}). Try again in a few minutes.`;
}

export function assignErrorMessage(error: HttpErrorResponse): string {
  if (error.status !== 409) return errorMessage(error);
  return ['Someone else assigned this controller.', problemDetail(error)].filter(Boolean).join(' ');
}
