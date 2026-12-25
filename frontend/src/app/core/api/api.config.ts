import { HttpInterceptorFn, HttpClient, HttpErrorResponse, HttpResponse } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Router } from '@angular/router';
import { Observable, catchError, map, shareReplay, switchMap, tap, throwError } from 'rxjs';
import { MailboxSessionService } from '../auth/mailbox-session.service';
import { API_BASE_URL } from './api-base-url';

export { API_BASE_URL } from './api-base-url';

interface AntiforgeryResponse {
  requestToken: string;
}

@Injectable({ providedIn: 'root' })
export class AntiforgeryTokenService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);
  private readonly tokens = new Map<string, Observable<string>>();

  getToken(mailboxId: string | null, authorization?: string): Observable<string> {
    const key = mailboxId ?? '';
    const existing = this.tokens.get(key);
    if (existing) {
      return existing;
    }

    const tokenRequest = this.http
      .get<AntiforgeryResponse>(`${this.apiBaseUrl}/antiforgery`, {
        headers: authorization ? { Authorization: `Bearer ${authorization}` } : {},
      })
      .pipe(
        map((response) => {
          if (!response.requestToken) {
            throw new Error('The API did not return an antiforgery token.');
          }
          return response.requestToken;
        }),
        catchError((error: unknown) => {
          this.tokens.delete(key);
          return throwError(() => error);
        }),
        shareReplay({ bufferSize: 1, refCount: false }),
      );
    this.tokens.set(key, tokenRequest);
    return tokenRequest;
  }
}

const safeMethods = new Set(['GET', 'HEAD', 'OPTIONS']);

export const apiInterceptor: HttpInterceptorFn = (request, next) => {
  const apiBaseUrl = inject(API_BASE_URL).replace(/\/+$/, '');
  const isApiRequest =
    request.url === apiBaseUrl || request.url.startsWith(`${apiBaseUrl}/`);

  if (!isApiRequest) {
    return next(request);
  }

  const session = inject(MailboxSessionService);
  const router = inject(Router, { optional: true });
  const mailboxId = session.mailboxId();
  const version = session.version;
  const isPublicRequest = request.url === `${apiBaseUrl}/antiforgery`
    || request.url === `${apiBaseUrl}/mailboxes/public`
    || (request.url === `${apiBaseUrl}/mailboxes` && request.method === 'POST')
    || (request.method === 'POST' && /^\/mailboxes\/[^/]+\/unlock$/.test(request.url.slice(apiBaseUrl.length)));
  const token = mailboxId && !isPublicRequest ? session.credentialsFor(mailboxId)?.token : undefined;
  const credentialedRequest = request.clone({
    withCredentials: true,
    ...(token ? { setHeaders: { Authorization: `Bearer ${token}` } } : {}),
  });
  const send = (csrf?: string) => next(csrf
    ? credentialedRequest.clone({ setHeaders: { 'X-CSRF-TOKEN': csrf } })
    : credentialedRequest).pipe(
      tap((event) => {
        if (token && event instanceof HttpResponse && event.status >= 200 && event.status < 300) {
          session.recordActivity(token, version, event.headers.get('X-Mailbox-Token'));
        }
      }),
      catchError((error: unknown) => {
        if (token && error instanceof HttpErrorResponse && error.status === 401 && session.expire(token, version)) {
          void router?.navigateByUrl('/');
        }
        return throwError(() => error);
      }),
    );
  return safeMethods.has(request.method)
    ? send()
    : inject(AntiforgeryTokenService).getToken(token ? mailboxId : null, token).pipe(switchMap(send));
};
