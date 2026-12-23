import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { API_BASE_URL, apiInterceptor } from './core/api/api.config';
import { AuthService } from './core/auth/auth.service';
import { routes } from './app.routes';

describe('authenticated routes', () => {
  const apiBaseUrl = 'https://localhost:7041/api';
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter(routes),
        provideHttpClient(withInterceptors([apiInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: apiBaseUrl },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('redirects anonymous users to login without rendering protected content', async () => {
    const harness = await RouterTestingHarness.create();
    const navigation = harness.navigateByUrl('/');
    await new Promise((resolve) => setTimeout(resolve, 0));
    http.expectOne(`${apiBaseUrl}/auth/me`).flush(
      { error: 'Unauthorized' },
      { status: 401, statusText: 'Unauthorized' },
    );
    await navigation;

    expect(TestBed.inject(Router).url).toBe('/login');
    expect(harness.routeNativeElement?.textContent).toContain('Sign in');
    expect(harness.routeNativeElement?.textContent).not.toContain('Private workspace');
  });

  it('renders the user-management screen for an authenticated Admin', async () => {
    TestBed.inject(AuthService).currentUser.set({
      id: 'admin-1',
      username: 'admin',
      displayName: 'Admin',
      roles: ['Admin'],
    });

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/admin/users');
    http.expectOne(`${apiBaseUrl}/admin/users`).flush([]);
    harness.detectChanges();

    expect(TestBed.inject(Router).url).toBe('/admin/users');
    expect(harness.routeNativeElement?.textContent).toContain('Manage users');
  });

  it('keeps authenticated Users out of the Admin user-management screen', async () => {
    TestBed.inject(AuthService).currentUser.set({
      id: 'user-1',
      username: 'user',
      displayName: 'User',
      roles: ['User'],
    });

    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/admin/users');

    expect(TestBed.inject(Router).url).toBe('/');
    expect(harness.routeNativeElement?.textContent).toContain('Mailbox overview');
    expect(harness.routeNativeElement?.textContent).not.toContain('Manage users');
  });
});
