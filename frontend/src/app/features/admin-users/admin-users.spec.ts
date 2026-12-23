import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { API_BASE_URL, apiInterceptor } from '../../core/api/api.config';
import { AuthService } from '../../core/auth/auth.service';
import { routes } from '../../app.routes';

describe('AdminUsers', () => {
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
    TestBed.inject(AuthService).currentUser.set({
      id: 'admin-1',
      username: 'admin',
      displayName: 'Admin',
      roles: ['Admin'],
    });
  });

  afterEach(() => http.verify());

  it('lists accounts and adds a newly created User account', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/admin/users');
    http.expectOne(`${apiBaseUrl}/admin/users`).flush([
      { id: 'user-1', username: 'one', displayName: 'One User' },
    ]);
    harness.detectChanges();

    expect(harness.routeNativeElement?.textContent).toContain('one');
    const root = harness.routeNativeElement!;
    const username = root.querySelector<HTMLInputElement>('#user-username');
    expect(username).not.toBeNull();
    username!.value = 'two';
    username!.dispatchEvent(new Event('input'));
    const displayName = root.querySelector<HTMLInputElement>('#display-name')!;
    displayName.value = 'Two User';
    displayName.dispatchEvent(new Event('input'));
    const password = root.querySelector<HTMLInputElement>('#temporary-password')!;
    password.value = 'StrongPassword123!';
    password.dispatchEvent(new Event('input'));
    root.querySelector('form')!.dispatchEvent(new Event('submit'));

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    const request = http.expectOne(`${apiBaseUrl}/admin/users`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      username: 'two',
      displayName: 'Two User',
      password: 'StrongPassword123!',
    });
    request.flush(
      { id: 'user-2', username: 'two', displayName: 'Two User' },
      { status: 201, statusText: 'Created' },
    );
    harness.detectChanges();

    expect(harness.routeNativeElement?.textContent).toContain('two');
  });

  it('shows the API validation error when account creation fails', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/admin/users');
    http.expectOne(`${apiBaseUrl}/admin/users`).flush([]);
    harness.detectChanges();

    const root = harness.routeNativeElement!;
    const username = root.querySelector<HTMLInputElement>('#user-username')!;
    username.value = 'bad';
    username.dispatchEvent(new Event('input'));
    const displayName = root.querySelector<HTMLInputElement>('#display-name')!;
    displayName.value = 'Bad User';
    displayName.dispatchEvent(new Event('input'));
    const password = root.querySelector<HTMLInputElement>('#temporary-password')!;
    password.value = 'StrongPassword123!';
    password.dispatchEvent(new Event('input'));
    root.querySelector('form')!.dispatchEvent(new Event('submit'));

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    http.expectOne(`${apiBaseUrl}/admin/users`).flush(
      { error: 'An account with this username already exists.' },
      { status: 409, statusText: 'Conflict' },
    );
    harness.detectChanges();

    expect(harness.routeNativeElement?.textContent).toContain('An account with this username already exists.');
  });
});
