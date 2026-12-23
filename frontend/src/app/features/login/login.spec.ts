import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { apiInterceptor } from '../../core/api/api.config';
import { AuthService, AuthenticatedUser } from '../../core/auth/auth.service';

describe('AuthService', () => {
  const apiBaseUrl = '/api';
  let auth: AuthService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([apiInterceptor])),
        provideHttpClientTesting(),
      ],
    });
    auth = TestBed.inject(AuthService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('logs in with credentials and an antiforgery token', async () => {
    const user: AuthenticatedUser = {
      id: 'user-1',
      username: 'user',
      displayName: 'Example User',
      roles: ['User'],
    };
    const login = firstValueFrom(auth.login('admin', 'StrongPassword123!'));
    const tokenRequest = http.expectOne(`${apiBaseUrl}/auth/antiforgery`);
    expect(tokenRequest.request.method).toBe('GET');
    expect(tokenRequest.request.withCredentials).toBe(true);
    tokenRequest.flush({ requestToken: 'csrf-token' });
    const loginRequest = http.expectOne(`${apiBaseUrl}/auth/login`);
    expect(loginRequest.request.method).toBe('POST');
    expect(loginRequest.request.withCredentials).toBe(true);
    expect(loginRequest.request.headers.get('X-CSRF-TOKEN')).toBe('csrf-token');
    expect(loginRequest.request.body).toEqual({
      username: 'admin',
      password: 'StrongPassword123!',
    });
    loginRequest.flush(user);

    await expect(login).resolves.toEqual(user);
    expect(auth.currentUser()).toEqual(user);
  });

  it('keeps the session anonymous when login is rejected', async () => {
    const login = firstValueFrom(auth.login('user@example.test', 'wrong-password'));
    http.expectOne(`${apiBaseUrl}/auth/antiforgery`)
      .flush({ requestToken: 'csrf-token' });
    http.expectOne(`${apiBaseUrl}/auth/login`)
      .flush({ error: 'Unauthorized' }, { status: 401, statusText: 'Unauthorized' });

    await expect(login).rejects.toMatchObject({ status: 401 });
    expect(auth.currentUser()).toBeNull();
  });
});
