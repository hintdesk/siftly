import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { ComponentFixture, TestBed } from '@angular/core/testing';
import { provideRouter } from '@angular/router';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { API_BASE_URL, apiInterceptor } from '../../core/api/api.config';
import { MailboxCategoryDashboard } from '../../core/api/dashboard-api.service';
import { SyncJobStatus } from '../../core/api/jobs-api.service';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { MailboxJobsService } from '../../core/jobs/mailbox-jobs.service';
import { Dashboard } from './dashboard';

describe('Dashboard', () => {
  const apiBaseUrl = 'https://localhost:7041/api';
  const mailbox = { id: 'mailbox-1', name: 'Work', host: 'imap.example.test', port: 993,
    username: 'work@example.test', categoryGroupIds: [] };
  const categoriesUrl = `${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories`;
  const emailsUrl = (categoryId: string, page: number) =>
    `${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories/${categoryId}/emails?page=${page}`;
  let http: HttpTestingController;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [
        provideRouter([]),
        provideHttpClient(withInterceptors([apiInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: apiBaseUrl },
      ],
    });
    http = TestBed.inject(HttpTestingController);
    TestBed.inject(MailboxSessionService).establish('mailbox-1', 'secret', 'token');
  });

  afterEach(() => http.verify());

  function render(dashboard: MailboxCategoryDashboard, groups: unknown[] = []): ComponentFixture<Dashboard> {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1`).flush(mailbox);
    http.expectOne(categoriesUrl).flush(dashboard);
    http.expectOne(`${apiBaseUrl}/category-groups`).flush(groups);
    fixture.detectChanges();
    return fixture;
  }

  function cards(fixture: ComponentFixture<Dashboard>): HTMLButtonElement[] {
    return Array.from((fixture.nativeElement as HTMLElement)
      .querySelectorAll<HTMLButtonElement>('[aria-label="Category email counts"] li button'));
  }

  function rows(fixture: ComponentFixture<Dashboard>): HTMLTableRowElement[] {
    return Array.from((fixture.nativeElement as HTMLElement)
      .querySelectorAll<HTMLTableRowElement>('section[aria-labelledby="category-emails-heading"] tbody tr'));
  }

  function expectEmailRequest(categoryId: string, page: number) {
    http.match(`${apiBaseUrl}/antiforgery`).forEach((request) => request.flush({ requestToken: 'csrf' }));
    const request = http.expectOne(emailsUrl(categoryId, page));
    expect(request.request.method).toBe('POST');
    expect(request.request.body).toEqual({ password: 'secret' });
    return request;
  }

  it('renders category cards grouped by category group with their share of the mailbox', () => {
    const fixture = render({
      mailboxId: 'mailbox-1', totalEmails: 4,
      categories: [
        { categoryId: 'category-1', name: 'Billing', count: 2 },
        { categoryId: 'category-2', name: 'Technical', count: 1 },
        { categoryId: 'category-3', name: 'Loose', count: 1 },
      ],
    }, [{ id: 'group-1', name: 'Support', createdAt: '', mailboxIds: ['mailbox-1'], categories: [
      { id: 'category-2', name: 'Technical', description: null },
      { id: 'category-1', name: 'Billing', description: null },
    ] }]);

    const text = fixture.nativeElement.textContent as string;
    expect(text).toContain('Work');
    expect(text).toContain('Support');
    expect(text).toContain('Other categories');
    const items = cards(fixture);
    expect(items.map((card) => card.getAttribute('data-category-id')))
      .toEqual(['category-1', 'category-2', 'category-3']);
    expect(items[0].getAttribute('aria-label')).toBe('Billing: 2 emails, 50% of mailbox');
    expect(items[1].getAttribute('aria-label')).toBe('Technical: 1 email, 25% of mailbox');
    expect(items[0].querySelector<HTMLElement>('[aria-hidden="true"] > span')?.style.width).toBe('50%');
  });

  it('summarises the mailbox in the header subtitle instead of stat cards', () => {
    const fixture = render({
      mailboxId: 'mailbox-1', totalEmails: 20,
      categories: [
        { categoryId: 'category-1', name: 'Billing', count: 12 },
        { categoryId: 'category-2', name: 'Technical', count: 8 },
      ],
    });

    const subtitle = (fixture.nativeElement as HTMLElement).querySelector('#dashboard-summary')!;
    expect(subtitle.textContent?.replace(/\s+/g, ' ').trim())
      .toBe('work@example.test·20 emails·2 categories');
    expect(fixture.nativeElement.querySelector('dl')).toBeNull();
  });

  it('uses singular labels for a single email and category', () => {
    const fixture = render({
      mailboxId: 'mailbox-1', totalEmails: 1,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 1 }],
    });

    expect((fixture.nativeElement as HTMLElement).querySelector('#dashboard-summary')!.textContent
      ?.replace(/\s+/g, ' ').trim()).toBe('work@example.test·1 email·1 category');
  });

  it('shows an empty state when the mailbox has no labelled emails', () => {
    const fixture = render({
      mailboxId: 'mailbox-1', totalEmails: 0,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 0 }],
    });

    expect(fixture.nativeElement.textContent).toContain('No classified emails yet.');
    expect(fixture.nativeElement.textContent).toContain('then click Sync.');
    expect(fixture.nativeElement.textContent).not.toContain('account menu');
    expect(cards(fixture)).toHaveLength(0);
  });

  it('starts a sync from the dashboard button and disables it while the job runs', () => {
    const fixture = render({ mailboxId: 'mailbox-1', totalEmails: 0, categories: [] });
    const button = () => fixture.nativeElement.querySelector('#dashboard-sync') as HTMLButtonElement;
    expect(button().textContent?.trim()).toBe('Sync');
    expect(button().disabled).toBe(false);

    button().click();
    fixture.detectChanges();
    expect(button().disabled).toBe(true);
    expect(button().textContent?.trim()).toBe('Syncing…');
    http.expectOne(`${apiBaseUrl}/antiforgery`).flush({ requestToken: 'csrf' });
    const sync = http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1/sync`);
    expect(sync.request.body).toEqual({ password: 'secret' });
    sync.flush({ jobId: 'job1' });
    fixture.detectChanges();
    expect(button().disabled).toBe(true);

    TestBed.inject(MailboxJobsService).report({ id: 'job1', mailboxId: 'mailbox-1', type: 1,
      status: SyncJobStatus.Succeeded, completedItems: 0, totalItems: 0, createdAt: '', startedAt: null,
      completedAt: null, errorSummary: null });
    fixture.detectChanges();
    http.match(categoriesUrl).forEach((request) => request.flush({ mailboxId: 'mailbox-1', totalEmails: 0, categories: [] }));
    http.match(`${apiBaseUrl}/category-groups`).forEach((request) => request.flush([]));
    fixture.detectChanges();
    expect(button().disabled).toBe(false);
    expect(button().textContent?.trim()).toBe('Sync');
  });

  it('shows the selected category emails in a table and loads the next page', () => {
    const fixture = render({
      mailboxId: 'mailbox-1', totalEmails: 11,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 11 }],
    });

    cards(fixture)[0].click();
    fixture.detectChanges();
    expectEmailRequest('category-1', 1).flush({
      totalCount: 11,
      emails: [{ id: 'email-1', sender: 'sender@example.test', subject: 'Invoice',
        receivedAt: '2026-01-13T10:00:00Z', textBody: 'First email body' }],
    });
    fixture.detectChanges();
    const [row] = rows(fixture);
    expect(row.textContent).toContain('sender@example.test');
    expect(row.textContent).toContain('Invoice');
    expect(row.textContent).toContain('First email body');
    expect(row.querySelector('time')?.getAttribute('datetime')).toBe('2026-01-13T10:00:00Z');
    expect(row.querySelector('time')?.textContent?.trim()).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Page 1 of 2');

    const next = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>)
      .find((button) => button.textContent?.includes('Next'));
    next!.click();
    fixture.detectChanges();
    expectEmailRequest('category-1', 2).flush({
      totalCount: 11,
      emails: [{ id: 'email-2', sender: 'other@example.test', subject: 'Earlier',
        receivedAt: '2026-01-01T10:00:00Z', textBody: 'Second email body' }],
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Second email body');
    expect(fixture.nativeElement.textContent).not.toContain('First email body');
    expect(fixture.nativeElement.textContent).toContain('Page 2 of 2');
  });

  it('cancels the previous category request and shows an empty category', () => {
    const fixture = render({
      mailboxId: 'mailbox-1', totalEmails: 1,
      categories: [
        { categoryId: 'category-1', name: 'Billing', count: 1 },
        { categoryId: 'category-2', name: 'Other', count: 0 },
      ],
    });
    const [first, second] = cards(fixture);
    first.click();
    const firstRequest = expectEmailRequest('category-1', 1);
    second.click();
    expect(firstRequest.cancelled).toBe(true);
    expectEmailRequest('category-2', 1).flush({ totalCount: 0, emails: [] });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Other emails');
    expect(fixture.nativeElement.textContent).toContain('No emails in this category');

    fixture.componentInstance.selectMailbox('');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Other emails');
  });

  it('surfaces an email loading error and allows retrying', () => {
    const fixture = render({
      mailboxId: 'mailbox-1', totalEmails: 1,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 1 }],
    });
    cards(fixture)[0].click();
    expectEmailRequest('category-1', 1).flush({}, { status: 500, statusText: 'Server error' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Unable to load category emails.');
    const retry = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>)
      .find((button) => button.textContent?.includes('Try again'));
    retry!.click();
    expectEmailRequest('category-1', 1).flush({ totalCount: 0, emails: [] });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No emails in this category');
  });

  it('limits previews to 200 characters and expands each email independently', () => {
    const fixture = render({
      mailboxId: 'mailbox-1', totalEmails: 4,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 4 }],
    });
    const category = { categoryId: 'category-1', name: 'Billing', count: 4 };
    fixture.componentInstance.selectCategory(category);
    const exactBody = `${'a'.repeat(197)}\n😀x`;
    const longBody = `${exactBody}z`;
    const response = {
      totalCount: 4,
      emails: [
        { id: 'long', sender: 'a@example.test', subject: 'Long email', receivedAt: '2026-01-13T10:00:00Z', textBody: longBody },
        { id: 'exact', sender: 'b@example.test', subject: 'Exact limit', receivedAt: '2026-01-12T10:00:00Z', textBody: exactBody },
        { id: 'short', sender: 'c@example.test', subject: 'Short email', receivedAt: '2026-01-11T10:00:00Z', textBody: 'Short body' },
        { id: 'second-long', sender: 'd@example.test', subject: 'Another long email', receivedAt: '2026-01-10T10:00:00Z', textBody: longBody },
      ],
    };
    expectEmailRequest('category-1', 1).flush(response);
    fixture.detectChanges();
    const items = rows(fixture);
    const preview = items[0].querySelector('p[id]')!.textContent!;
    expect(Array.from(preview)).toHaveLength(200);
    expect(preview).toBe(`${'a'.repeat(197)}\n😀…`);
    expect(items[1].querySelector('p[id]')?.textContent).toBe(exactBody);
    expect(items[2].textContent).toContain('Short body');
    expect(items[2].querySelector('button')).toBeNull();

    const toggle = items[0].querySelector('button')!;
    expect(toggle.textContent).toContain('Show more');
    toggle.click();
    fixture.detectChanges();
    expect(items[0].querySelector('p[id]')?.textContent).toBe(longBody);
    expect(items[3].querySelector('p[id]')?.textContent).toBe(preview);
    expect(toggle.textContent).toContain('Show less');
    expect(toggle.getAttribute('aria-expanded')).toBe('true');
    toggle.click();
    fixture.detectChanges();
    expect(items[0].querySelector('p[id]')?.textContent).toBe(preview);
    toggle.click();
    fixture.detectChanges();
    fixture.componentInstance.selectCategory(category);
    expectEmailRequest('category-1', 1).flush(response);
    fixture.detectChanges();
    expect(rows(fixture)[0].querySelector('p[id]')?.textContent).toBe(preview);
  });

  it('reloads counts and the open email page after a mailbox job succeeds', () => {
    const fixture = render({
      mailboxId: 'mailbox-1', totalEmails: 1,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 1 }],
    });
    cards(fixture)[0].click();
    expectEmailRequest('category-1', 1).flush({ totalCount: 0, emails: [] });

    const session = TestBed.inject(MailboxSessionService);
    session.jobId.set('job-1');
    TestBed.inject(MailboxJobsService).report({ id: 'job-1', mailboxId: 'mailbox-1', type: 2,
      status: SyncJobStatus.Succeeded, completedItems: 1, totalItems: 1, createdAt: '', startedAt: null,
      completedAt: null, errorSummary: null });
    fixture.detectChanges();

    http.expectOne(categoriesUrl).flush({ mailboxId: 'mailbox-1', totalEmails: 3,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 3 }] });
    http.expectOne(`${apiBaseUrl}/category-groups`).flush([]);
    expectEmailRequest('category-1', 1).flush({ totalCount: 0, emails: [] });
    fixture.detectChanges();
    expect(cards(fixture)[0].getAttribute('aria-label')).toBe('Billing: 3 emails, 100% of mailbox');
  });
});
