import { HttpClient, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiInterceptor } from '../api/api.config';
import { MailboxSessionService } from './mailbox-session.service';

describe('MailboxSessionService', () => {
  let session: MailboxSessionService;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([apiInterceptor])), provideHttpClientTesting()],
    });
    session = TestBed.inject(MailboxSessionService);
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => http.verify());

  it('retains credentials only after successful unlock and clears them on lock', async () => {
    const unlock = firstValueFrom(session.unlock('mailbox-1', 'mail-password'));
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf-token' });
    const request = http.expectOne('/api/mailboxes/mailbox-1/unlock');
    expect(request.request.body).toEqual({ password: 'mail-password' });
    request.flush({ token: 'mailbox-token' });
    await unlock;

    expect(session.mailboxId()).toBe('mailbox-1');
    expect(session.credentialsFor('mailbox-1')).toEqual({
      token: 'mailbox-token', password: 'mail-password',
    });
    expect(session.credentialsFor('mailbox-2')).toBeNull();
    session.lock();
    expect(session.mailboxId()).toBeNull();
    expect(session.credentialsFor('mailbox-1')).toBeNull();
  });

  it('does not retain a password after an unsuccessful unlock', async () => {
    const unlock = firstValueFrom(session.unlock('mailbox-1', 'wrong'));
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf-token' });
    http.expectOne('/api/mailboxes/mailbox-1/unlock')
      .flush(null, { status: 401, statusText: 'Unauthorized' });

    await expect(unlock).rejects.toMatchObject({ status: 401 });
    expect(session.mailboxId()).toBeNull();
    expect(session.credentialsFor('mailbox-1')).toBeNull();
  });

  it('fetches a mailbox-bound antiforgery token after unlocking and when switching mailboxes', async () => {
    const unlock = firstValueFrom(session.unlock('mailbox-1', 'secret'));
    const anonymous = http.expectOne('/api/antiforgery');
    expect(anonymous.request.headers.has('Authorization')).toBe(false);
    anonymous.flush({ requestToken: 'anonymous-csrf' });
    http.expectOne('/api/mailboxes/mailbox-1/unlock').flush({ token: 'token-1' });
    await unlock;

    const client = TestBed.inject(HttpClient);
    client.post('/api/category-groups', { name: 'Group' }).subscribe();
    const csrf1 = http.expectOne('/api/antiforgery');
    expect(csrf1.request.headers.get('Authorization')).toBe('Bearer token-1');
    csrf1.flush({ requestToken: 'mailbox-1-csrf' });
    const create1 = http.expectOne('/api/category-groups');
    expect(create1.request.headers.get('X-CSRF-TOKEN')).toBe('mailbox-1-csrf');
    create1.flush({});

    session.establish('mailbox-2', 'secret-2', 'token-2');
    client.post('/api/category-groups', { name: 'Other' }).subscribe();
    const csrf2 = http.expectOne('/api/antiforgery');
    expect(csrf2.request.headers.get('Authorization')).toBe('Bearer token-2');
    csrf2.flush({ requestToken: 'mailbox-2-csrf' });
    const create2 = http.expectOne('/api/category-groups');
    expect(create2.request.headers.get('X-CSRF-TOKEN')).toBe('mailbox-2-csrf');
    create2.flush({});

    session.lock();
    client.post('/api/mailboxes/mailbox-2/unlock', { password: 'secret-2' }).subscribe();
    const publicRequest = http.expectOne('/api/mailboxes/mailbox-2/unlock');
    expect(publicRequest.request.headers.get('X-CSRF-TOKEN')).toBe('anonymous-csrf');
    publicRequest.flush({ token: 'token-2' });
  });

  it('does not restore a session after it was locked while unlocking', async () => {
    const unlock = firstValueFrom(session.unlock('mailbox-1', 'mail-password'));
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf-token' });
    const request = http.expectOne('/api/mailboxes/mailbox-1/unlock');
    session.lock();
    request.flush({ token: 'mailbox-token' });

    await expect(unlock).rejects.toThrow('The mailbox unlock request is no longer active.');
    expect(session.credentialsFor('mailbox-1')).toBeNull();
  });

  it('uses the mailbox token only for API requests and clears it after expiry', async () => {
    const unlock = firstValueFrom(session.unlock('mailbox-1', 'secret'));
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    http.expectOne('/api/mailboxes/mailbox-1/unlock').flush({ token: 'token-1' });
    await unlock;
    const client = TestBed.inject(HttpClient);
    client.get('https://external.example/data').subscribe();
    const external = http.expectOne('https://external.example/data');
    expect(external.request.headers.has('Authorization')).toBe(false);
    external.flush({});
    client.get('/api/dashboard').subscribe({ error: () => {} });
    const api = http.expectOne('/api/dashboard');
    expect(api.request.headers.get('Authorization')).toBe('Bearer token-1');
    api.flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(session.mailboxId()).toBeNull();
  });

  it('accepts a refreshed token without letting stale responses or 401s replace the session', () => {
    session.establish('mailbox-1', 'secret', 'old');
    const client = TestBed.inject(HttpClient);
    client.get('/api/first').subscribe();
    client.get('/api/second').subscribe();
    client.get('/api/third').subscribe({ error: () => {} });
    const first = http.expectOne('/api/first');
    const second = http.expectOne('/api/second');
    const third = http.expectOne('/api/third');
    second.flush({}, { headers: { 'X-Mailbox-Token': 'new' } });
    first.flush({}, { headers: { 'X-Mailbox-Token': 'stale' } });
    third.flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(session.credentialsFor('mailbox-1')).toEqual({ token: 'new', password: 'secret' });
    client.get('/api/fourth').subscribe();
    const fourth = http.expectOne('/api/fourth');
    expect(fourth.request.headers.get('Authorization')).toBe('Bearer new');
    fourth.flush({});
  });

  it('does not refresh or expire a newly opened mailbox with an old response', () => {
    session.establish('mailbox-1', 'first', 'old');
    TestBed.inject(HttpClient).get('/api/first').subscribe({ error: () => {} });
    const request = http.expectOne('/api/first');
    session.lock();
    session.establish('mailbox-2', 'second', 'old');
    request.flush(null, { status: 401, statusText: 'Unauthorized' });
    expect(session.credentialsFor('mailbox-2')).toEqual({ token: 'old', password: 'second' });
  });

  describe('inactivity expiry', () => {
    const hour = 60 * 60 * 1000;

    beforeEach(() => vi.useFakeTimers());
    afterEach(() => { session.lock(); vi.useRealTimers(); });

    it('clears credentials and marks the session expired after eight idle hours', () => {
      session.establish('mailbox-1', 'secret', 'token');
      vi.advanceTimersByTime(8 * hour - 1);
      expect(session.credentialsFor('mailbox-1')?.password).toBe('secret');
      vi.advanceTimersByTime(1);
      expect(session.credentialsFor('mailbox-1')).toBeNull();
      expect(session.mailboxId()).toBeNull();
      expect(session.expired()).toBe(true);
    });

    it('renews inactivity on authenticated responses with and without refreshed tokens', () => {
      session.establish('mailbox-1', 'secret', 'token');
      const client = TestBed.inject(HttpClient);
      vi.advanceTimersByTime(7 * hour);
      client.get('/api/dashboard').subscribe();
      http.expectOne('/api/dashboard').flush({});
      vi.advanceTimersByTime(7 * hour);
      client.get('/api/dashboard').subscribe();
      http.expectOne('/api/dashboard').flush({}, { headers: { 'X-Mailbox-Token': 'new' } });
      vi.advanceTimersByTime(7 * hour);
      expect(session.credentialsFor('mailbox-1')).toEqual({ token: 'new', password: 'secret' });
      vi.advanceTimersByTime(hour);
      expect(session.expired()).toBe(true);
    });

    it('does not renew inactivity for failed or public requests', () => {
      session.establish('mailbox-1', 'secret', 'token');
      const client = TestBed.inject(HttpClient);
      vi.advanceTimersByTime(7 * hour);
      client.get('/api/dashboard').subscribe({ error: () => {} });
      http.expectOne('/api/dashboard').flush(null, { status: 500, statusText: 'Error' });
      client.get('/api/mailboxes/public').subscribe();
      const publicRequest = http.expectOne('/api/mailboxes/public');
      expect(publicRequest.request.headers.has('Authorization')).toBe(false);
      publicRequest.flush([]);
      vi.advanceTimersByTime(hour);
      expect(session.credentialsFor('mailbox-1')).toBeNull();
      expect(session.expired()).toBe(true);
    });

    it('cancels the timer on manual lock without marking the session expired', () => {
      session.establish('mailbox-1', 'secret', 'token');
      session.lock();
      vi.advanceTimersByTime(8 * hour);
      expect(session.expired()).toBe(false);
    });

    it('does not let an old timer or response affect a newer session', () => {
      session.establish('mailbox-1', 'first', 'token');
      TestBed.inject(HttpClient).get('/api/dashboard').subscribe();
      const oldRequest = http.expectOne('/api/dashboard');
      vi.advanceTimersByTime(7 * hour);
      session.lock();
      session.establish('mailbox-2', 'second', 'token');
      vi.advanceTimersByTime(hour);
      expect(session.credentialsFor('mailbox-2')?.password).toBe('second');
      oldRequest.flush({}, { headers: { 'X-Mailbox-Token': 'stale' } });
      vi.advanceTimersByTime(7 * hour);
      expect(session.credentialsFor('mailbox-2')).toBeNull();
      expect(session.expired()).toBe(true);
    });

    it('checks the deadline before returning credentials when timers were delayed', () => {
      session.establish('mailbox-1', 'secret', 'token');
      vi.setSystemTime(Date.now() + 8 * hour);
      expect(session.credentialsFor('mailbox-1')).toBeNull();
      expect(session.expired()).toBe(true);
    });
  });
});
