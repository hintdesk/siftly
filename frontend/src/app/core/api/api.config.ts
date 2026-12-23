import { HttpInterceptorFn, HttpClient } from '@angular/common/http';
import { Injectable, InjectionToken, inject } from '@angular/core';
import { Observable, finalize, map, of, shareReplay, switchMap } from 'rxjs';

export const API_BASE_URL = new InjectionToken<string>('API_BASE_URL', {
  providedIn: 'root',
  factory: () => '/api',
});

interface AntiforgeryResponse {
  requestToken: string;
}

@Injectable({ providedIn: 'root' })
export class AntiforgeryTokenService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);
  private token: string | null = null;
  private tokenRequest: Observable<string> | null = null;

  getToken(): Observable<string> {
    if (this.token) {
      return of(this.token);
    }

    if (!this.tokenRequest) {
      this.tokenRequest = this.http
        .get<AntiforgeryResponse>(`${this.apiBaseUrl}/auth/antiforgery`)
        .pipe(
          map((response) => {
            if (!response.requestToken) {
              throw new Error('The API did not return an antiforgery token.');
            }

            this.token = response.requestToken;
            return response.requestToken;
          }),
          finalize(() => {
            this.tokenRequest = null;
          }),
          shareReplay({ bufferSize: 1, refCount: false }),
        );
    }

    return this.tokenRequest;
  }

  clear(): void {
    this.token = null;
    this.tokenRequest = null;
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

  const credentialedRequest = request.clone({ withCredentials: true });
  if (safeMethods.has(request.method)) {
    return next(credentialedRequest);
  }

  return inject(AntiforgeryTokenService)
    .getToken()
    .pipe(
      switchMap((token) =>
        next(credentialedRequest.clone({ setHeaders: { 'X-CSRF-TOKEN': token } })),
      ),
    );
};
