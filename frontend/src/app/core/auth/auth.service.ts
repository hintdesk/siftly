import { HttpClient } from '@angular/common/http';
import { Injectable, inject, signal } from '@angular/core';
import { Observable, catchError, of, tap, throwError } from 'rxjs';
import { API_BASE_URL, AntiforgeryTokenService } from '../api/api.config';

export interface AuthenticatedUser {
  id: string;
  username: string;
  displayName: string;
  roles: string[];
}

@Injectable({ providedIn: 'root' })
export class AuthService {
  readonly currentUser = signal<AuthenticatedUser | null>(null);
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);
  private readonly antiforgery = inject(AntiforgeryTokenService);

  login(username: string, password: string): Observable<AuthenticatedUser> {
    return this.http
      .post<AuthenticatedUser>(`${this.apiBaseUrl}/auth/login`, { username, password })
      .pipe(
        tap((user) => {
          this.currentUser.set(user);
          this.antiforgery.clear();
        }),
        catchError((error: unknown) => {
          this.currentUser.set(null);
          return throwError(() => error);
        }),
      );
  }

  logout(): Observable<void> {
    return this.http.post<void>(`${this.apiBaseUrl}/auth/logout`, null).pipe(
      tap(() => {
        this.currentUser.set(null);
        this.antiforgery.clear();
      }),
    );
  }

  loadCurrentUser(): Observable<AuthenticatedUser> {
    const user = this.currentUser();
    if (user) {
      return of(user);
    }

    return this.http.get<AuthenticatedUser>(`${this.apiBaseUrl}/auth/me`).pipe(
      tap((authenticatedUser) => this.currentUser.set(authenticatedUser)),
      catchError((error: unknown) => {
        this.currentUser.set(null);
        return throwError(() => error);
      }),
    );
  }

  changePassword(currentPassword: string, newPassword: string): Observable<void> {
    return this.http.post<void>(`${this.apiBaseUrl}/auth/change-password`, {
      currentPassword,
      newPassword,
    });
  }
}
