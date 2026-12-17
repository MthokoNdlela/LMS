import { HttpErrorResponse } from '@angular/common/http';
import { apiError, apiErrorFromBlob } from './errors';

describe('apiErrorFromBlob', () => {
  it('reads the problem detail of a failed download', async () => {
    const body = new Blob([JSON.stringify({ detail: 'Choose the purpose of this export.' })], { type: 'application/json' });

    expect(await apiErrorFromBlob(new HttpErrorResponse({ status: 422, error: body }))).toBe('Choose the purpose of this export.');
  });

  it('falls back when the body is not JSON', async () => {
    const error = new HttpErrorResponse({ status: 500, error: new Blob(['oops']) });

    expect(await apiErrorFromBlob(error)).toBe('Request failed (500).');
  });
});

describe('apiError', () => {
  it('reports an unreachable API', () => {
    expect(apiError(new HttpErrorResponse({ status: 0 }))).toContain('Cannot reach the API');
  });

  it('uses the problem detail', () => {
    const error = new HttpErrorResponse({ status: 409, error: { title: 'Conflict', detail: 'Loan has payments.' } });
    expect(apiError(error)).toBe('Loan has payments.');
  });

  it('flattens validation errors', () => {
    const error = new HttpErrorResponse({
      status: 400,
      error: { title: 'One or more validation errors occurred.', errors: { Amount: ['Too high.'], Term: ['Too low.'] } },
    });
    expect(apiError(error)).toBe('Amount: Too high. | Term: Too low.');
  });

  it('falls back to a generic message for unknown errors', () => {
    expect(apiError(new Error('boom'))).toBe('Something went wrong.');
    expect(apiError(new HttpErrorResponse({ status: 500 }))).toBe('Request failed (500).');
  });
});
