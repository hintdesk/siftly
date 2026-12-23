import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { API_BASE_URL, apiInterceptor } from '../../core/api/api.config';
import { AuthService } from '../../core/auth/auth.service';
import { MailboxApiService } from '../../core/api/mailbox-api.service';
import { routes } from '../../app.routes';
import { Mailboxes } from './mailboxes';

describe('Mailboxes', () => {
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
      id: 'user-1',
      username: 'user',
      displayName: 'User',
      roles: ['User'],
    });
  });

  afterEach(() => http.verify());

  it('creates a mailbox with assigned groups and displays its initial job inline', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/mailboxes');
    http.expectOne(`${apiBaseUrl}/mailboxes`).flush([]);
    http.expectOne(`${apiBaseUrl}/category-groups`).flush([
      {
        id: 'group-1',
        name: 'Operations',
        createdAt: '2026-12-23T00:00:00Z',
        categories: [],
        mailboxIds: [],
      },
    ]);
    harness.detectChanges();

    const component = harness.routeDebugElement?.componentInstance as Mailboxes;
    component.name = 'Work';
    component.host = 'imap.example.test';
    component.port = 993;
    component.username = 'user@example.test';
    component.password = 'MailboxSecret123!';
    component.selectedGroupIds = ['group-1'];
    component.createMailbox();

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    const request = http.expectOne(`${apiBaseUrl}/mailboxes`);
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({
      name: 'Work',
      host: 'imap.example.test',
      port: 993,
      username: 'user@example.test',
      password: 'MailboxSecret123!',
      categoryGroupIds: ['group-1'],
    });
    request.flush(
      {
        mailbox: {
          id: 'mailbox-1',
          name: 'Work',
          host: 'imap.example.test',
          port: 993,
          username: 'user@example.test',
          categoryGroupIds: ['group-1'],
        },
        initialJobId: 'job-1',
      },
      { status: 202, statusText: 'Accepted' },
    );
    harness.detectChanges();

    expect(component.password).toBe('');
    expect(harness.routeNativeElement?.textContent).toContain('Work');
    expect(harness.routeNativeElement?.textContent).toContain('Connect mailbox');
    expect(component.jobIdForMailbox('mailbox-1')).toBe('job-1');
    await new Promise((resolve) => setTimeout(resolve, 0));

    const initialJobRequest = http.expectOne(`${apiBaseUrl}/sync-jobs/job-1`);
    initialJobRequest.flush({
      id: 'job-1',
      mailboxId: 'mailbox-1',
      type: 0,
      status: 0,
      completedItems: 0,
      totalItems: 10,
      createdAt: '2026-12-23T00:00:00Z',
      startedAt: null,
      completedAt: null,
      errorSummary: null,
    });
    harness.detectChanges();

    expect(harness.routeNativeElement?.textContent).toContain('Queued');
    const buttons = Array.from(harness.routeNativeElement?.querySelectorAll('button') ?? []);
    expect(buttons.find((button) => button.textContent?.includes('Sync'))?.disabled).toBe(true);
    expect(buttons.find((button) => button.textContent?.includes('Resync all'))?.disabled).toBe(true);
  });

  it('uses the mailbox Sync and Resync-all endpoints to enqueue jobs', async () => {
    const mailboxApi = TestBed.inject(MailboxApiService);

    mailboxApi.sync('mailbox-1').subscribe();
    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    const syncRequest = http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1/sync`);
    expect(syncRequest.request.method).toBe('POST');
    syncRequest.flush({ jobId: 'sync-job' }, { status: 202, statusText: 'Accepted' });

    mailboxApi.resyncAll('mailbox-1').subscribe();
    const resyncRequest = http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1/resync-all`);
    expect(resyncRequest.request.method).toBe('POST');
    resyncRequest.flush({ jobId: 'resync-job' }, { status: 202, statusText: 'Accepted' });
  });

  it('updates an existing mailbox group assignment after the API confirms it', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/mailboxes');
    http.expectOne(`${apiBaseUrl}/mailboxes`).flush([
      {
        id: 'mailbox-1',
        name: 'Work',
        host: 'imap.example.test',
        port: 993,
        username: 'user@example.test',
        categoryGroupIds: [],
      },
    ]);
    http.expectOne(`${apiBaseUrl}/category-groups`).flush([
      {
        id: 'group-1',
        name: 'Operations',
        createdAt: '2026-12-23T00:00:00Z',
        categories: [],
        mailboxIds: [],
      },
    ]);
    harness.detectChanges();

    const assignmentCheckbox =
      harness.routeNativeElement?.querySelector<HTMLInputElement>('article input[type="checkbox"]');
    expect(assignmentCheckbox).not.toBeNull();
    assignmentCheckbox!.checked = true;
    assignmentCheckbox!.dispatchEvent(new Event('change', { bubbles: true }));

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    const assignmentRequest = http.expectOne(
      `${apiBaseUrl}/category-groups/group-1/mailboxes/mailbox-1`,
    );
    expect(assignmentRequest.request.method).toBe('POST');
    assignmentRequest.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();

    const component = harness.routeDebugElement?.componentInstance as Mailboxes;
    expect(component.mailboxes()[0].categoryGroupIds).toEqual(['group-1']);
  });

  it('clears the submitted mailbox password when the connection test fails', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/mailboxes');
    http.expectOne(`${apiBaseUrl}/mailboxes`).flush([]);
    http.expectOne(`${apiBaseUrl}/category-groups`).flush([]);
    harness.detectChanges();

    const component = harness.routeDebugElement?.componentInstance as Mailboxes;
    component.name = 'Work';
    component.host = 'imap.example.test';
    component.username = 'user@example.test';
    component.password = 'MailboxSecret123!';
    component.createMailbox();

    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });
    http.expectOne(`${apiBaseUrl}/mailboxes`).flush(
      { error: 'Unable to connect to the mailbox using TLS.' },
      { status: 400, statusText: 'Bad Request' },
    );

    expect(component.password).toBe('');
    expect(component.errorMessage()).toContain('Unable to connect to the mailbox using TLS.');
  });

  it('keeps another mailbox locked while concurrent job requests are being accepted', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/mailboxes');
    http.expectOne(`${apiBaseUrl}/mailboxes`).flush([
      {
        id: 'mailbox-1',
        name: 'Work',
        host: 'imap.example.test',
        port: 993,
        username: 'one@example.test',
        categoryGroupIds: [],
      },
      {
        id: 'mailbox-2',
        name: 'Personal',
        host: 'imap.example.test',
        port: 993,
        username: 'two@example.test',
        categoryGroupIds: [],
      },
    ]);
    http.expectOne(`${apiBaseUrl}/category-groups`).flush([]);
    harness.detectChanges();

    const component = harness.routeDebugElement?.componentInstance as Mailboxes;
    component.syncMailbox('mailbox-1');
    component.resyncAll('mailbox-2');
    http.expectOne(`${apiBaseUrl}/auth/antiforgery`).flush({ requestToken: 'csrf-token' });

    http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1/sync`).flush(
      { jobId: 'job-1' },
      { status: 202, statusText: 'Accepted' },
    );
    expect(component.isBusy('mailbox-2')).toBe(true);

    http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-2/resync-all`).flush(
      { jobId: 'job-2' },
      { status: 202, statusText: 'Accepted' },
    );
    expect(component.isBusy('mailbox-1')).toBe(true);
    expect(component.isBusy('mailbox-2')).toBe(true);
  });
});
