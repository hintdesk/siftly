import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { API_BASE_URL, apiInterceptor } from '../../core/api/api.config';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { Dashboard } from './dashboard';

describe('Dashboard', () => {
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
    TestBed.inject(MailboxSessionService).establish('mailbox-1', 'secret', 'token');
  });

  afterEach(() => http.verify());

  it('automatically renders the unlocked mailbox category counts', () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1`).flush(
      {
        id: 'mailbox-1',
        name: 'Work',
        host: 'imap.example.test',
        port: 993,
        username: 'work@example.test',
        categoryGroupIds: [],
      },
    );
    fixture.detectChanges();

    http.expectNone(`${apiBaseUrl}/dashboard/mailboxes/mailbox-2/categories`);

    const request = http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories`);
    expect(request.request.method).toBe('GET');
    request.flush({
      mailboxId: 'mailbox-1',
      totalEmails: 2,
      categories: [
        { categoryId: 'category-1', name: 'Billing', count: 2 },
        { categoryId: 'category-2', name: 'Technical', count: 1 },
      ],
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Work');
    expect(fixture.nativeElement.textContent).toContain('Billing');
    expect(fixture.nativeElement.textContent).toContain('Technical');
    expect(fixture.nativeElement.textContent).toContain('2');
    expect(fixture.nativeElement.textContent).toContain('1');
    expect(fixture.nativeElement.textContent).toContain('2 emails');
    const categories = Array.from(
      (fixture.nativeElement as HTMLElement).querySelectorAll<HTMLLIElement>(
        'ul[aria-label="Category email counts"] li',
      ),
    );
    expect(categories).toHaveLength(2);
    expect(categories[0].textContent).toContain('Billing');
    expect(categories[0].textContent).toContain('2 emails');
    expect(categories[1].textContent).toContain('Technical');
    expect(categories[1].textContent).toContain('1 email');
    expect(
      categories[0].querySelector<HTMLElement>('div[aria-hidden="true"] > div')?.style.width,
    ).toBe('100%');
    expect(
      categories[1].querySelector<HTMLElement>('div[aria-hidden="true"] > div')?.style.width,
    ).toBe('50%');
  });

  it('shows an empty state when the selected mailbox has no emails or labels', () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1`).flush(
      {
        id: 'mailbox-1',
        name: 'Work',
        host: 'imap.example.test',
        port: 993,
        username: 'work@example.test',
        categoryGroupIds: [],
      },
    );
    fixture.detectChanges();

    http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories`).flush({
      mailboxId: 'mailbox-1',
      totalEmails: 0,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 0 }],
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('No classified emails yet.');
    expect(fixture.nativeElement.textContent).not.toContain('Category counts');
  });

  it('shows the selected category emails and loads the next page', () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1`).flush(
      { id: 'mailbox-1', name: 'Work', host: 'imap.example.test', port: 993,
        username: 'work@example.test', categoryGroupIds: [] },
    );
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories`).flush({
      mailboxId: 'mailbox-1', totalEmails: 11,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 11 }],
    });
    fixture.detectChanges();

    const category = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>)
      .find((button) => button.textContent?.includes('Billing'));
    expect(category).toBeDefined();
    category!.click();
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories/category-1/emails?page=1`).flush({
      totalCount: 11,
      emails: [{ id: 'email-1', sender: 'sender@example.test', subject: 'Invoice',
        receivedAt: '2026-01-13T10:00:00Z', textBody: 'First email body' }],
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('sender@example.test');
    expect(fixture.nativeElement.textContent).toContain('Invoice');
    expect(fixture.nativeElement.textContent).toContain('First email body');
    expect(fixture.nativeElement.querySelector('time')?.getAttribute('datetime'))
      .toBe('2026-01-13T10:00:00Z');
    expect(fixture.nativeElement.querySelector('time')?.textContent?.trim()).toBeTruthy();
    expect(fixture.nativeElement.textContent).toContain('Page 1 of 2');

    const next = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>)
      .find((button) => button.textContent?.includes('Next'));
    expect(next).toBeDefined();
    next!.click();
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories/category-1/emails?page=2`).flush({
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
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1`).flush(
      { id: 'mailbox-1', name: 'Work', host: 'imap.example.test', port: 993,
        username: 'work@example.test', categoryGroupIds: [] },
    );
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories`).flush({
      mailboxId: 'mailbox-1', totalEmails: 1,
      categories: [
        { categoryId: 'category-1', name: 'Billing', count: 1 },
        { categoryId: 'category-2', name: 'Other', count: 0 },
      ],
    });
    fixture.detectChanges();
    const buttons = (fixture.nativeElement as HTMLElement)
      .querySelectorAll<HTMLButtonElement>('ul[aria-label="Category email counts"] button');
    buttons[0].click();
    const first = http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories/category-1/emails?page=1`);
    buttons[1].click();
    expect(first.cancelled).toBe(true);
    http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories/category-2/emails?page=1`)
      .flush({ totalCount: 0, emails: [] });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Other emails');
    expect(fixture.nativeElement.textContent).toContain('No emails in this category');

    fixture.componentInstance.selectMailbox('');
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).not.toContain('Other emails');
  });

  it('surfaces an email loading error and allows retrying', () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1`).flush(
      { id: 'mailbox-1', name: 'Work', host: 'imap.example.test', port: 993,
        username: 'work@example.test', categoryGroupIds: [] },
    );
    http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories`).flush({
      mailboxId: 'mailbox-1', totalEmails: 1,
      categories: [{ categoryId: 'category-1', name: 'Billing', count: 1 }],
    });
    fixture.detectChanges();
    (fixture.nativeElement.querySelector('ul[aria-label="Category email counts"] button') as HTMLButtonElement).click();
    const url = `${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories/category-1/emails?page=1`;
    http.expectOne(url).flush({}, { status: 500, statusText: 'Server error' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Unable to load category emails.');
    const retry = Array.from(fixture.nativeElement.querySelectorAll('button') as NodeListOf<HTMLButtonElement>)
      .find((button) => button.textContent?.includes('Try again'));
    retry!.click();
    http.expectOne(url).flush({ totalCount: 0, emails: [] });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('No emails in this category');
  });

  it('limits previews to 200 characters and expands each email independently', () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/mailboxes/mailbox-1`).flush(
      { id: 'mailbox-1', name: 'Work', host: 'imap.example.test', port: 993,
        username: 'work@example.test', categoryGroupIds: [] },
    );
    http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories`).flush({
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
    const url = `${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories/category-1/emails?page=1`;
    http.expectOne(url).flush(response);
    fixture.detectChanges();
    const items = (fixture.nativeElement as HTMLElement)
      .querySelectorAll<HTMLLIElement>('section[aria-labelledby="category-emails-heading"] ul > li');
    const preview = items[0].querySelector('p[id]')!.textContent!;
    expect(Array.from(preview)).toHaveLength(200);
    expect(preview).toBe(`${'a'.repeat(197)}\n😀…`);
    expect(items[1].querySelector('p[id]')?.textContent).toBe(exactBody);
    expect(items[1].querySelector('button')).toBeNull();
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
    http.expectOne(url).flush(response);
    fixture.detectChanges();
    const firstItem = (fixture.nativeElement as HTMLElement)
      .querySelector<HTMLLIElement>('section[aria-labelledby="category-emails-heading"] ul > li')!;
    expect(firstItem.querySelector('p[id]')?.textContent).toBe(preview);
  });
});
