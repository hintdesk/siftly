import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { By } from '@angular/platform-browser';
import { provideRouter } from '@angular/router';
import { RouterTestingHarness } from '@angular/router/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { API_BASE_URL, apiInterceptor } from '../../core/api/api.config';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { routes } from '../../app.routes';
import { CategoryGroups } from './category-groups';

describe('CategoryGroups', () => {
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
    TestBed.inject(MailboxSessionService).establish('mailbox-1', 'secret', 'token');
  });

  afterEach(() => http.verify());

  it('creates an owned group and adds a category to it', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/categories');
    http.expectOne(`${apiBaseUrl}/category-groups`).flush([]);
    harness.detectChanges();

    const component = harness.fixture.debugElement.query(By.directive(CategoryGroups)).componentInstance as CategoryGroups;
    component.groupName = 'Operations';
    component.createGroup();
    http.expectOne(`${apiBaseUrl}/antiforgery`).flush({ requestToken: 'csrf-token' });
    http.expectOne(`${apiBaseUrl}/category-groups`).flush(
      {
        id: 'group-1',
        name: 'Operations',
        createdAt: '2026-12-23T00:00:00Z',
        categories: [],
        mailboxIds: [],
      },
      { status: 201, statusText: 'Created' },
    );
    harness.detectChanges();

    expect(harness.routeNativeElement?.textContent).toContain('Operations');

    const groupNameInput =
      harness.routeNativeElement?.querySelector<HTMLInputElement>('#group-name-group-1');
    expect(groupNameInput).not.toBeNull();
    groupNameInput!.value = 'Finance';
    groupNameInput!.dispatchEvent(new Event('input', { bubbles: true }));
    const saveGroupButton = Array.from(
      harness.routeNativeElement?.querySelectorAll('button') ?? [],
    ).find((button) => button.textContent?.includes('Save group'));
    saveGroupButton?.click();

    const updateGroupRequest = http.expectOne(`${apiBaseUrl}/category-groups/group-1`);
    expect(updateGroupRequest.request.method).toBe('PUT');
    expect(updateGroupRequest.request.body).toEqual({ name: 'Finance' });
    updateGroupRequest.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('Finance');

    component.categoryNameByGroup['group-1'] = 'Invoices';
    component.categoryDescriptionByGroup['group-1'] = 'Supplier invoices';
    component.createCategory('group-1');
    const categoryRequest = http.expectOne(`${apiBaseUrl}/category-groups/group-1/categories`);
    expect(categoryRequest.request.method).toBe('POST');
    expect(categoryRequest.request.body).toEqual({
      name: 'Invoices',
      description: 'Supplier invoices',
    });
    categoryRequest.flush(
      { id: 'category-1', name: 'Invoices', description: 'Supplier invoices' },
      { status: 201, statusText: 'Created' },
    );
    harness.detectChanges();

    expect(harness.routeNativeElement?.textContent).toContain('Invoices');

    const categoryNameInput =
      harness.routeNativeElement?.querySelector<HTMLInputElement>('#category-name-category-1');
    const categoryDescriptionInput =
      harness.routeNativeElement?.querySelector<HTMLInputElement>('#category-description-category-1');
    expect(categoryNameInput).not.toBeNull();
    expect(categoryDescriptionInput).not.toBeNull();
    categoryNameInput!.value = 'Bills';
    categoryNameInput!.dispatchEvent(new Event('input', { bubbles: true }));
    categoryDescriptionInput!.value = 'Monthly payments';
    categoryDescriptionInput!.dispatchEvent(new Event('input', { bubbles: true }));
    const saveCategoryButton = harness.routeNativeElement?.querySelector<HTMLButtonElement>(
      '[aria-label="Save category category-1"]',
    );
    expect(saveCategoryButton).not.toBeNull();
    saveCategoryButton!.click();

    const updateCategoryRequest = http.expectOne(
      `${apiBaseUrl}/category-groups/group-1/categories/category-1`,
    );
    expect(updateCategoryRequest.request.method).toBe('PUT');
    expect(updateCategoryRequest.request.body).toEqual({
      name: 'Bills',
      description: 'Monthly payments',
    });
    updateCategoryRequest.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('Bills');

    harness.routeNativeElement
      ?.querySelector<HTMLButtonElement>('[aria-label="Delete category category-1"]')
      ?.click();
    http.expectOne(`${apiBaseUrl}/category-groups/group-1/categories/category-1`)
      .flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).not.toContain('Bills');

    harness.routeNativeElement
      ?.querySelector<HTMLButtonElement>('[aria-label="Delete group group-1"]')
      ?.click();
    http.expectOne(`${apiBaseUrl}/category-groups/group-1`)
      .flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(harness.routeNativeElement?.textContent).toContain('Create a category group to get started.');
  });

  it('toggles whether a group is used to classify the unlocked mailbox', async () => {
    const harness = await RouterTestingHarness.create();
    await harness.navigateByUrl('/settings/categories');
    http.expectOne(`${apiBaseUrl}/category-groups`).flush([
      { id: 'group-1', name: 'School', createdAt: '', categories: [], mailboxIds: ['mailbox-1'] },
    ]);
    harness.detectChanges();
    const toggle = () => harness.routeNativeElement!.querySelector<HTMLButtonElement>('[role="switch"]')!;
    expect(toggle().getAttribute('aria-checked')).toBe('true');

    toggle().click();
    http.expectOne(`${apiBaseUrl}/antiforgery`).flush({ requestToken: 'csrf-token' });
    const remove = http.expectOne(`${apiBaseUrl}/category-groups/group-1/mailboxes/mailbox-1`);
    expect(remove.request.method).toBe('DELETE');
    remove.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(toggle().getAttribute('aria-checked')).toBe('false');

    toggle().click();
    const assign = http.expectOne(`${apiBaseUrl}/category-groups/group-1/mailboxes/mailbox-1`);
    expect(assign.request.method).toBe('POST');
    assign.flush(null, { status: 204, statusText: 'No Content' });
    harness.detectChanges();
    expect(toggle().getAttribute('aria-checked')).toBe('true');
    expect(harness.routeNativeElement!.textContent).toContain('Run Resync all');
  });
});