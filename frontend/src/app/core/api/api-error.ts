import { HttpErrorResponse } from '@angular/common/http';

export function getApiErrorMessage(error: unknown, fallback: string): string {
  if (!(error instanceof HttpErrorResponse)) {
    return fallback;
  }

  const body: unknown = error.error;
  if (typeof body !== 'object' || body === null) {
    return fallback;
  }

  const details = body as Record<string, unknown>;
  if (Array.isArray(details['errors'])) {
    const messages = details['errors'].filter(
      (message: unknown): message is string => typeof message === 'string' && message.length > 0,
    );
    if (messages.length > 0) {
      return messages.join(' ');
    }
  }

  return typeof details['error'] === 'string' && details['error'].length > 0
    ? details['error']
    : fallback;
}
