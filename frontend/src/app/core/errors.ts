import { HttpErrorResponse } from '@angular/common/http';

interface ProblemDetails {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
}

// Turns an API error (RFC 9110 problem details) into one readable message.
export function apiError(error: unknown): string {
  if (!(error instanceof HttpErrorResponse)) return 'Something went wrong.';
  if (error.status === 0) return 'Cannot reach the API. Is it running?';

  const problem = error.error as ProblemDetails | string | null;
  if (typeof problem === 'string' && problem) return problem;
  if (problem && typeof problem === 'object') {
    if (problem.errors) {
      return Object.entries(problem.errors)
        .map(([field, messages]) => `${field}: ${messages.join(' ')}`)
        .join(' | ');
    }
    if (problem.detail) return problem.detail;
    if (problem.title) return problem.title;
  }
  return error.status === 403 ? 'You are not allowed to do that.' : `Request failed (${error.status}).`;
}

// A download that fails still carries a JSON problem, but as a Blob. Read it, then report it like any other error.
export async function apiErrorFromBlob(error: unknown): Promise<string> {
  if (error instanceof HttpErrorResponse && error.error instanceof Blob) {
    try {
      const body = JSON.parse(await error.error.text()) as unknown;
      return apiError(new HttpErrorResponse({ status: error.status, error: body }));
    } catch {
      return apiError(new HttpErrorResponse({ status: error.status }));
    }
  }
  return apiError(error);
}
