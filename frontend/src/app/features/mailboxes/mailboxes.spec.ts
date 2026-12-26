import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiInterceptor } from '../../core/api/api.config';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { Mailboxes } from './mailboxes';

describe('Mailbox landing', () => {
  let http: HttpTestingController;
  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [
      provideRouter([]), provideHttpClient(withInterceptors([apiInterceptor])), provideHttpClientTesting(),
      { provide: Router, useValue: { navigateByUrl: vi.fn().mockResolvedValue(true) } },
    ] });
    http = TestBed.inject(HttpTestingController);
  });
  afterEach(() => http.verify());

  it('lists public mailboxes and unlocks the selected mailbox', () => {
    const fixture = TestBed.createComponent(Mailboxes);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/public').flush([{ id: 'm1', name: 'Work' }]);
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Work');
    fixture.componentInstance.selectMailbox('m1');
    fixture.componentInstance.unlockPassword = 'secret';
    fixture.componentInstance.unlock();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes/m1/unlock');
    expect(request.request.body).toEqual({ password: 'secret' });
    request.flush({ token: 'token' });
    expect(TestBed.inject(MailboxSessionService).credentialsFor('m1')).toEqual({ token: 'token', password: 'secret' });
    expect(fixture.componentInstance.unlockPassword).toBe('');
    expect(TestBed.inject(MailboxSessionService).mailboxName()).toBe('Work');
    expect(TestBed.inject(Router).navigateByUrl).toHaveBeenCalledWith('/dashboard');
  });

  it('establishes a session from creation and starts initial job tracking', () => {
    const fixture = TestBed.createComponent(Mailboxes);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/public').flush([]);
    Object.assign(fixture.componentInstance, { name: 'Work', host: 'imap.example', port: 993, username: 'user', password: 'secret', syncFromDate: '2026-01-15' });
    fixture.componentInstance.createMailbox();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes');
    expect(request.request.body).toEqual({ name: 'Work', host: 'imap.example', port: 993, username: 'user', password: 'secret', categoryGroupIds: [], syncFromDate: '2026-01-15' });
    request.flush({ mailbox: { id: 'm1', name: 'Work' }, token: 'token', initialJobId: 'job1' });
    expect(TestBed.inject(MailboxSessionService).credentialsFor('m1')).toEqual({ token: 'token', password: 'secret' });
    expect(fixture.componentInstance.password).toBe('');
    expect(TestBed.inject(MailboxSessionService).jobId()).toBe('job1');
    expect(TestBed.inject(Router).navigateByUrl).toHaveBeenCalledWith('/dashboard');
  });

  it('defaults the sync-from date to one week ago and disallows future dates', () => {
    vi.useFakeTimers({ toFake: ['Date'] });
    vi.setSystemTime(new Date(2026, 11, 26, 9, 0));
    try {
      const fixture = TestBed.createComponent(Mailboxes);
      fixture.detectChanges();
      http.expectOne('/api/mailboxes/public').flush([]);
      fixture.componentInstance.openCreate();
      fixture.detectChanges();
      const input = fixture.nativeElement.querySelector('#connect-sync-from') as HTMLInputElement;
      expect(fixture.componentInstance.syncFromDate).toBe('2026-12-19');
      expect(input.type).toBe('date');
      expect(input.max).toBe('2026-12-26');
      expect(fixture.nativeElement.textContent)
        .toContain('Initial sync and Resync all import emails received on or after this date.');
    } finally {
      vi.useRealTimers();
    }
  });

  it('displays an unlock error without retaining the password', () => {
    const fixture = TestBed.createComponent(Mailboxes);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/public').flush([{ id: 'm1', name: 'Work' }]);
    fixture.componentInstance.selectMailbox('m1');
    fixture.componentInstance.unlockPassword = 'bad';
    fixture.componentInstance.unlock();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    http.expectOne('/api/mailboxes/m1/unlock').flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(fixture.componentInstance.errorMessage()).toBeTruthy();
    expect(fixture.componentInstance.unlockPassword).toBe('');
    expect(TestBed.inject(MailboxSessionService).mailboxId()).toBeNull();
  });

  it('does not reopen a session if locked while creation is pending', () => {
    const fixture = TestBed.createComponent(Mailboxes);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/public').flush([]);
    Object.assign(fixture.componentInstance, { name: 'Work', host: 'imap.example', port: 993, username: 'user', password: 'secret' });
    fixture.componentInstance.createMailbox();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes');
    TestBed.inject(MailboxSessionService).lock();
    request.flush({ mailbox: { id: 'm1', name: 'Work' }, token: 'token', initialJobId: 'job1' });
    expect(TestBed.inject(MailboxSessionService).mailboxId()).toBeNull();
  });
});
