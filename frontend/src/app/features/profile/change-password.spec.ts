import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { API_BASE_URL, apiInterceptor } from '../../core/api/api.config';
import { ChangePassword } from './change-password';

describe('ChangePassword', () => {
  const apiBaseUrl = 'https://localhost:7041/api';
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([apiInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: apiBaseUrl },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('shows success after the password change is accepted', () => {
    const fixture = TestBed.createComponent(ChangePassword);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    component.currentPassword = 'OldPassword123!';
    component.newPassword = 'NewPassword123!';
    component.submit();

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    const request = http.expectOne(`${apiBaseUrl}/auth/change-password`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      currentPassword: 'OldPassword123!',
      newPassword: 'NewPassword123!',
    });
    request.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Password updated.');
  });

  it('shows the API error when the current password is rejected', () => {
    const fixture = TestBed.createComponent(ChangePassword);
    fixture.detectChanges();
    const component = fixture.componentInstance;
    component.currentPassword = 'WrongPassword123!';
    component.newPassword = 'NewPassword123!';
    component.submit();

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    http.expectOne(`${apiBaseUrl}/auth/change-password`).flush(
      { errors: ['Incorrect password.'] },
      { status: 400, statusText: 'Bad Request' },
    );
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Incorrect password.');
  });
});
