import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter, Router } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiInterceptor } from '../../core/api/api.config';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { Mailboxes, MailboxWorkspace } from './mailboxes';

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
  });

  it('establishes a session from creation and starts initial job tracking', () => {
    const fixture = TestBed.createComponent(Mailboxes);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/public').flush([]);
    Object.assign(fixture.componentInstance, { name: 'Work', host: 'imap.example', port: 993, username: 'user', password: 'secret' });
    fixture.componentInstance.createMailbox();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes');
    expect(request.request.body).toEqual({ name: 'Work', host: 'imap.example', port: 993, username: 'user', password: 'secret', categoryGroupIds: [] });
    request.flush({ mailbox: { id: 'm1', name: 'Work' }, token: 'token', initialJobId: 'job1' });
    expect(TestBed.inject(MailboxSessionService).credentialsFor('m1')).toEqual({ token: 'token', password: 'secret' });
    expect(fixture.componentInstance.password).toBe('');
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

  it('sends the in-memory password and bearer token when starting sync jobs', () => {
    TestBed.inject(MailboxSessionService).establish('m1', 'secret', 'token');
    const fixture = TestBed.createComponent(MailboxWorkspace);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/m1').flush({ id: 'm1', name: 'Work', categoryGroupIds: [] });
    http.expectOne('/api/category-groups').flush([]);
    fixture.componentInstance.startJob(false);
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes/m1/sync');
    expect(request.request.body).toEqual({ password: 'secret' });
    expect(request.request.headers.get('Authorization')).toBe('Bearer token');
    request.flush({ jobId: 'job1' });
    expect(TestBed.inject(MailboxSessionService).jobId()).toBe('job1');
  });

  it('resyncs with the password and assigns groups to the unlocked mailbox', () => {
    TestBed.inject(MailboxSessionService).establish('m1', 'secret', 'token');
    const fixture = TestBed.createComponent(MailboxWorkspace);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/m1').flush({ id: 'm1', name: 'Work', categoryGroupIds: [] });
    http.expectOne('/api/category-groups').flush([{ id: 'g1', name: 'Invoices', categories: [], mailboxIds: [] }]);
    fixture.detectChanges();
    const checkbox = fixture.nativeElement.querySelector('input[type=checkbox]') as HTMLInputElement;
    checkbox.click();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const assignment = http.expectOne('/api/category-groups/g1/mailboxes/m1');
    expect(assignment.request.headers.get('Authorization')).toBe('Bearer token');
    assignment.flush(null);
    expect(fixture.componentInstance.mailbox()?.categoryGroupIds).toEqual(['g1']);
    fixture.componentInstance.startJob(true);
    const resync = http.expectOne('/api/mailboxes/m1/resync-all');
    expect(resync.request.body).toEqual({ password: 'secret' });
    resync.flush({ jobId: 'job2' });
    expect(TestBed.inject(MailboxSessionService).jobId()).toBe('job2');
  });

  it('updates connection details using the session password and preserves group assignments', async () => {
    TestBed.inject(MailboxSessionService).establish('m1', 'secret', 'token');
    const fixture = TestBed.createComponent(MailboxWorkspace);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/m1').flush({
      id: 'm1', name: 'Work', host: 'imap.old', port: 993, username: 'user', categoryGroupIds: ['g1'],
    });
    http.expectOne('/api/category-groups').flush([]);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('#edit-mailbox') as HTMLButtonElement).click();
    fixture.detectChanges();
    await fixture.whenStable();
    const host = fixture.nativeElement.querySelector('#edit-host') as HTMLInputElement;
    host.value = 'imap.new';
    host.dispatchEvent(new Event('input'));
    fixture.nativeElement.querySelector('#edit-mailbox-form').dispatchEvent(new Event('submit'));
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes/m1');
    expect(request.request.method).toBe('PUT');
    expect(request.request.headers.get('Authorization')).toBe('Bearer token');
    expect(request.request.body).toEqual({
      name: 'Work', host: 'imap.new', port: 993, username: 'user', password: 'secret', categoryGroupIds: ['g1'],
    });
    request.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('imap.new');
  });

  it('displays validation failures without changing connection details', () => {
    TestBed.inject(MailboxSessionService).establish('m1', 'secret', 'token');
    const fixture = TestBed.createComponent(MailboxWorkspace);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/m1').flush({
      id: 'm1', name: 'Work', host: 'imap.old', port: 993, username: 'user', categoryGroupIds: [],
    });
    http.expectOne('/api/category-groups').flush([]);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('#edit-mailbox') as HTMLButtonElement).click();
    fixture.detectChanges();
    fixture.nativeElement.querySelector('#edit-mailbox-form').dispatchEvent(new Event('submit'));
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    http.expectOne('/api/mailboxes/m1').flush({ error: 'Unable to connect to the mailbox using TLS.' },
      { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Unable to connect to the mailbox using TLS.');
    expect(fixture.componentInstance.mailbox()?.host).toBe('imap.old');
  });

  it('requires explicit deletion confirmation and locks the mailbox on success', () => {
    const session = TestBed.inject(MailboxSessionService);
    session.establish('m1', 'secret', 'token');
    const fixture = TestBed.createComponent(MailboxWorkspace);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/m1').flush({
      id: 'm1', name: 'Work', host: 'imap.old', port: 993, username: 'user', categoryGroupIds: [],
    });
    http.expectOne('/api/category-groups').flush([]);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('#delete-mailbox') as HTMLButtonElement).click();
    fixture.detectChanges();
    http.expectNone('/api/mailboxes/m1');
    expect(fixture.nativeElement.textContent).toContain('Permanently');
    const cancel = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>)
      .find((button) => button.textContent?.trim() === 'Cancel')!;
    cancel.click();
    fixture.detectChanges();
    http.expectNone('/api/mailboxes/m1');
    (fixture.nativeElement.querySelector('#delete-mailbox') as HTMLButtonElement).click();
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('#confirm-delete-mailbox') as HTMLButtonElement).click();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes/m1');
    expect(request.request.method).toBe('DELETE');
    expect(request.request.headers.get('Authorization')).toBe('Bearer token');
    request.flush(null, { status: 204, statusText: 'No Content' });
    expect(session.mailboxId()).toBeNull();
    expect(TestBed.inject(Router).navigateByUrl).toHaveBeenCalledWith('/');
  });

  it('keeps the session after a delete conflict and shows the reason', () => {
    const session = TestBed.inject(MailboxSessionService);
    session.establish('m1', 'secret', 'token');
    const fixture = TestBed.createComponent(MailboxWorkspace);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/m1').flush({
      id: 'm1', name: 'Work', host: 'imap.old', port: 993, username: 'user', categoryGroupIds: [],
    });
    http.expectOne('/api/category-groups').flush([]);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('#delete-mailbox') as HTMLButtonElement).click();
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('#confirm-delete-mailbox') as HTMLButtonElement).click();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    http.expectOne('/api/mailboxes/m1').flush({ error: 'Wait for the mailbox job to finish before deleting it.' },
      { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Wait for the mailbox job to finish');
    expect(session.mailboxId()).toBe('m1');
  });

  it('does not lock a newly opened session when an old deletion completes', () => {
    const session = TestBed.inject(MailboxSessionService);
    session.establish('m1', 'first', 'token');
    const fixture = TestBed.createComponent(MailboxWorkspace);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/m1').flush({
      id: 'm1', name: 'Work', host: 'imap.old', port: 993, username: 'user', categoryGroupIds: [],
    });
    http.expectOne('/api/category-groups').flush([]);
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('#delete-mailbox') as HTMLButtonElement).click();
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('#confirm-delete-mailbox') as HTMLButtonElement).click();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const deletion = http.expectOne('/api/mailboxes/m1');
    session.establish('m2', 'second', 'token');
    deletion.flush(null, { status: 204, statusText: 'No Content' });
    expect(session.credentialsFor('m2')?.password).toBe('second');
    expect(TestBed.inject(Router).navigateByUrl).not.toHaveBeenCalled();
  });
});
