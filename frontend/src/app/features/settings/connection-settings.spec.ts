import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { Router, provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { apiInterceptor } from '../../core/api/api.config';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { ConnectionSettings } from './connection-settings';

describe('ConnectionSettings', () => {
  let http: HttpTestingController;
  let session: MailboxSessionService;
  const mailbox = { id: 'm1', name: 'Work', host: 'imap.old', port: 993, username: 'user', categoryGroupIds: ['g1'], syncFromDate: '2026-01-05' };

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [
      provideRouter([]), provideHttpClient(withInterceptors([apiInterceptor])), provideHttpClientTesting(),
      { provide: Router, useValue: { navigateByUrl: vi.fn().mockResolvedValue(true) } },
    ] });
    http = TestBed.inject(HttpTestingController);
    session = TestBed.inject(MailboxSessionService);
    session.establish('m1', 'secret', 'token');
  });
  afterEach(() => http.verify());

  async function render(): Promise<ComponentFixture<ConnectionSettings>> {
    const fixture = TestBed.createComponent(ConnectionSettings);
    fixture.detectChanges();
    http.expectOne('/api/mailboxes/m1').flush(mailbox);
    fixture.detectChanges();
    await fixture.whenStable();
    return fixture;
  }

  const button = (fixture: ComponentFixture<ConnectionSettings>, selector: string) =>
    fixture.nativeElement.querySelector(selector) as HTMLButtonElement;

  it('updates connection details using the session password and preserves group assignments', async () => {
    const fixture = await render();
    const host = fixture.nativeElement.querySelector('#edit-host') as HTMLInputElement;
    expect(host.value).toBe('imap.old');
    host.value = 'imap.new';
    host.dispatchEvent(new Event('input'));
    const name = fixture.nativeElement.querySelector('#edit-name') as HTMLInputElement;
    name.value = 'Office';
    name.dispatchEvent(new Event('input'));
    fixture.nativeElement.querySelector('#edit-mailbox-form').dispatchEvent(new Event('submit'));
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes/m1');
    expect(request.request.method).toBe('PUT');
    expect(request.request.headers.get('Authorization')).toBe('Bearer token');
    expect(request.request.body).toEqual({
      name: 'Office', host: 'imap.new', port: 993, username: 'user', password: 'secret', categoryGroupIds: ['g1'],
      syncFromDate: '2026-01-05',
    });
    request.flush(null, { status: 204, statusText: 'No Content' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('imap.new');
    expect(fixture.nativeElement.textContent).toContain('Connection saved.');
    expect(session.mailboxName()).toBe('Office');
  });

  it('edits the sync-from date, sends it on save and restores it on reset', async () => {
    const fixture = await render();
    const input = fixture.nativeElement.querySelector('#edit-sync-from') as HTMLInputElement;
    expect(input.type).toBe('date');
    expect(input.value).toBe('2026-01-05');
    expect(input.max).toMatch(/^\d{4}-\d{2}-\d{2}$/);
    expect(fixture.nativeElement.textContent)
      .toContain('Initial sync and Resync all import emails received on or after this date.');
    input.value = '2025-11-01';
    input.dispatchEvent(new Event('input'));
    const reset = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>)
      .find((item) => item.textContent?.trim() === 'Reset')!;
    reset.click();
    fixture.detectChanges();
    await fixture.whenStable();
    expect(fixture.componentInstance.editSyncFromDate).toBe('2026-01-05');
    fixture.componentInstance.editSyncFromDate = '2025-11-01';
    fixture.nativeElement.querySelector('#edit-mailbox-form').dispatchEvent(new Event('submit'));
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes/m1');
    expect(request.request.body.syncFromDate).toBe('2025-11-01');
    request.flush(null, { status: 204, statusText: 'No Content' });
    expect(fixture.componentInstance.mailbox()?.syncFromDate).toBe('2025-11-01');
  });

  it('displays validation failures without changing connection details', async () => {
    const fixture = await render();
    fixture.nativeElement.querySelector('#edit-mailbox-form').dispatchEvent(new Event('submit'));
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    http.expectOne('/api/mailboxes/m1').flush({ error: 'Unable to connect to the mailbox using TLS.' },
      { status: 400, statusText: 'Bad Request' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Unable to connect to the mailbox using TLS.');
    expect(fixture.componentInstance.mailbox()?.host).toBe('imap.old');
  });

  it('requires explicit deletion confirmation and locks the mailbox on success', async () => {
    const fixture = await render();
    button(fixture, '#delete-mailbox').click();
    fixture.detectChanges();
    http.expectNone('/api/mailboxes/m1');
    expect(fixture.nativeElement.textContent).toContain('Permanently');
    const cancel = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>)
      .find((item) => item.textContent?.trim() === 'Cancel')!;
    cancel.click();
    fixture.detectChanges();
    http.expectNone('/api/mailboxes/m1');
    button(fixture, '#delete-mailbox').click();
    fixture.detectChanges();
    button(fixture, '#confirm-delete-mailbox').click();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes/m1');
    expect(request.request.method).toBe('DELETE');
    expect(request.request.headers.get('Authorization')).toBe('Bearer token');
    request.flush(null, { status: 204, statusText: 'No Content' });
    expect(session.mailboxId()).toBeNull();
    expect(TestBed.inject(Router).navigateByUrl).toHaveBeenCalledWith('/');
  });

  it('keeps the session after a delete conflict and shows the reason', async () => {
    const fixture = await render();
    button(fixture, '#delete-mailbox').click();
    fixture.detectChanges();
    button(fixture, '#confirm-delete-mailbox').click();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    http.expectOne('/api/mailboxes/m1').flush({ error: 'Wait for the mailbox job to finish before deleting it.' },
      { status: 409, statusText: 'Conflict' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Wait for the mailbox job to finish');
    expect(session.mailboxId()).toBe('m1');
  });

  it('does not lock a newly opened session when an old deletion completes', async () => {
    const fixture = await render();
    button(fixture, '#delete-mailbox').click();
    fixture.detectChanges();
    button(fixture, '#confirm-delete-mailbox').click();
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const deletion = http.expectOne('/api/mailboxes/m1');
    session.establish('m2', 'second', 'token');
    deletion.flush(null, { status: 204, statusText: 'No Content' });
    expect(session.credentialsFor('m2')?.password).toBe('second');
    expect(TestBed.inject(Router).navigateByUrl).not.toHaveBeenCalled();
  });
});
