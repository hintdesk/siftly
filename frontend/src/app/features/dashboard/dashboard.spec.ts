import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { API_BASE_URL, apiInterceptor } from '../../core/api/api.config';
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
  });

  afterEach(() => http.verify());

  it('requires a mailbox selection and renders the selected mailbox category counts', () => {
    const fixture = TestBed.createComponent(Dashboard);
    fixture.detectChanges();
    http.expectOne(`${apiBaseUrl}/mailboxes`).flush([
      {
        id: 'mailbox-1',
        name: 'Work',
        host: 'imap.example.test',
        port: 993,
        username: 'work@example.test',
        categoryGroupIds: [],
      },
      {
        id: 'mailbox-2',
        name: 'Personal',
        host: 'imap.example.test',
        port: 993,
        username: 'personal@example.test',
        categoryGroupIds: [],
      },
    ]);
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Select a mailbox');
    http.expectNone(`${apiBaseUrl}/dashboard/mailboxes/mailbox-1/categories`);
    http.expectNone(`${apiBaseUrl}/dashboard/mailboxes/mailbox-2/categories`);

    const selector = fixture.nativeElement.querySelector('select') as HTMLSelectElement;
    selector.value = 'mailbox-2';
    selector.dispatchEvent(new Event('change', { bubbles: true }));
    fixture.detectChanges();

    const request = http.expectOne(`${apiBaseUrl}/dashboard/mailboxes/mailbox-2/categories`);
    expect(request.request.method).toBe('GET');
    request.flush({
      mailboxId: 'mailbox-2',
      totalEmails: 2,
      categories: [
        { categoryId: 'category-1', name: 'Billing', count: 2 },
        { categoryId: 'category-2', name: 'Technical', count: 1 },
      ],
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Personal');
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
    http.expectOne(`${apiBaseUrl}/mailboxes`).flush([
      {
        id: 'mailbox-1',
        name: 'Work',
        host: 'imap.example.test',
        port: 993,
        username: 'work@example.test',
        categoryGroupIds: [],
      },
    ]);
    fixture.detectChanges();

    const selector = fixture.nativeElement.querySelector('select') as HTMLSelectElement;
    selector.value = 'mailbox-1';
    selector.dispatchEvent(new Event('change', { bubbles: true }));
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
});
