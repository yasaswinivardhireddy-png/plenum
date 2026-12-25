import { HttpErrorResponse } from '@angular/common/http';
import { assignErrorMessage, errorMessage } from './error-message';

const error = (status: number, body: unknown = null) => new HttpErrorResponse({ status, error: body });

describe('error messages', () => {
  it('shows the explanation of the API', () => {
    expect(errorMessage(error(422, { title: 'Invalid', detail: 'The name is too long.' }))).toBe(
      'The name is too long.',
    );
  });

  it('says that the server did not answer when there is no connection', () => {
    expect(errorMessage(error(0, new ProgressEvent('error')))).toContain('The server did not answer.');
  });

  it('names the status when the answer has no explanation', () => {
    expect(errorMessage(error(502, '<html>Bad gateway</html>'))).toContain('(502)');
  });

  it('says that someone else was faster when an assignment gives 409', () => {
    expect(assignErrorMessage(error(409))).toBe('Someone else assigned this controller.');
    expect(assignErrorMessage(error(409, { detail: 'Zone Lab uses it.' }))).toBe(
      'Someone else assigned this controller. Zone Lab uses it.',
    );
  });
});
