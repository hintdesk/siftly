import { Component, DestroyRef, OnDestroy, OnInit, computed, effect, inject, signal, untracked } from '@angular/core';
import { DatePipe } from '@angular/common';
import { RouterLink } from '@angular/router';
import { Subscription } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { getApiErrorMessage } from '../../core/api/api-error';
import { CategoryApiService, CategoryGroup } from '../../core/api/category-api.service';
import {
  CategoryEmail, DashboardApiService, MailboxCategoryCount, MailboxCategoryDashboard,
} from '../../core/api/dashboard-api.service';
import { Mailbox, MailboxApiService } from '../../core/api/mailbox-api.service';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { MailboxJobsService } from '../../core/jobs/mailbox-jobs.service';
import { Icon } from '../../shared/icon';
import { accentAt } from '../../shared/palette';

interface EmailWithPreview extends CategoryEmail {
  preview: string;
}

interface EmailPageWithPreviews {
  totalCount: number;
  emails: EmailWithPreview[];
}

interface CategoryCard extends MailboxCategoryCount {
  accent: ReturnType<typeof accentAt>;
}

interface CategorySection {
  id: string;
  name: string | null;
  categories: CategoryCard[];
}

const pageSize = 10;

function emailPreview(body: string): string {
  let preview = '';
  let characterCount = 0;
  for (const character of body) {
    characterCount++;
    if (characterCount > 200) {
      return `${preview}…`;
    }
    if (characterCount < 200) {
      preview += character;
    }
  }
  return body;
}

@Component({
  imports: [DatePipe, Icon, RouterLink],
  selector: 'app-dashboard',
  template: `
    <section class="mx-auto max-w-7xl px-4 py-8 sm:px-6 lg:px-8">
      <div class="flex flex-wrap items-center justify-between gap-4">
        <div class="min-w-0">
          <p class="text-sm font-medium text-indigo-600">Dashboard</p>
          <h1 class="mt-1 truncate text-2xl font-semibold tracking-tight text-slate-900 sm:text-3xl">{{ selectedMailboxName() }}</h1>
          @if (mailboxes()[0]; as mailbox) {
            <p id="dashboard-summary" class="mt-1.5 flex flex-wrap items-center gap-x-2 text-sm text-slate-500">
              <span class="truncate">{{ mailbox.username }}</span>
              @if (dashboard(); as data) {
                <span aria-hidden="true" class="text-slate-300">·</span>
                <span><span class="font-semibold tabular-nums text-slate-700">{{ data.totalEmails }}</span> {{ data.totalEmails === 1 ? 'email' : 'emails' }}</span>
                <span aria-hidden="true" class="text-slate-300">·</span>
                <span><span class="font-semibold tabular-nums text-slate-700">{{ data.categories.length }}</span> {{ data.categories.length === 1 ? 'category' : 'categories' }}</span>
              }
            </p>
          }
        </div>
        <button id="dashboard-sync" type="button" class="btn-primary shrink-0" [disabled]="jobs.busy()" (click)="jobs.start('sync')">
          <app-icon name="sync" [class.animate-spin]="jobs.busy()" /> {{ jobs.busy() ? 'Syncing…' : 'Sync' }}
        </button>
      </div>

      @if (errorMessage()) {
        <p class="alert-error mt-6" role="alert"><app-icon name="alert" class="mt-0.5" /> {{ errorMessage() }}</p>
      }

      @if (loadingMailboxes() || (selectedMailboxId && loadingDashboard())) {
        <div class="mt-8 grid gap-4 sm:grid-cols-2 lg:grid-cols-4" role="status" aria-label="Loading dashboard">
          @for (placeholder of [1, 2, 3, 4]; track placeholder) {
            <div class="card h-32 animate-pulse bg-slate-100/60"></div>
          }
        </div>
      } @else if (mailboxes().length === 0) {
        <p class="card mt-8 p-10 text-center text-slate-500">Connect a mailbox before viewing its dashboard.</p>
      } @else if (dashboard(); as data) {
        @if (!hasCategoryLabels(data)) {
          <div class="card mt-8 flex flex-col items-center px-6 py-14 text-center" role="status">
            <span class="flex size-12 items-center justify-center rounded-2xl bg-indigo-50 text-indigo-500">
              <app-icon name="inbox" [size]="24" />
            </span>
            <h2 class="mt-4 font-semibold text-slate-900">No classified emails yet.</h2>
            <p class="mt-1 max-w-md text-sm text-slate-500">
              Add categories in <a routerLink="/settings/categories" class="font-medium text-indigo-600 hover:text-indigo-500">Settings</a>,
              then click Sync.
            </p>
          </div>
        } @else {
          <div class="mt-8 space-y-8" aria-label="Category email counts" role="list">
            @for (section of sections(); track section.id) {
              <section role="listitem">
                @if (section.name) {
                  <h2 class="mb-3 flex items-center gap-2 text-sm font-semibold uppercase tracking-wide text-slate-500">
                    <app-icon name="tag" [size]="14" /> {{ section.name }}
                  </h2>
                }
                <ul class="grid gap-4 sm:grid-cols-2 lg:grid-cols-4">
                  @for (category of section.categories; track category.categoryId) {
                    <li>
                      <button type="button" [attr.data-category-id]="category.categoryId"
                        [attr.aria-label]="category.name + ': ' + category.count + (category.count === 1 ? ' email, ' : ' emails, ') + share(category.count, data) + '% of mailbox'"
                        class="card group flex h-full w-full flex-col p-5 text-left transition hover:-translate-y-0.5 hover:shadow-md focus-visible:outline-2 focus-visible:outline-indigo-500"
                        [class.ring-2]="selectedCategory()?.categoryId === category.categoryId"
                        [class.ring-indigo-500]="selectedCategory()?.categoryId === category.categoryId"
                        [attr.aria-pressed]="selectedCategory()?.categoryId === category.categoryId"
                        (click)="selectCategory(category)">
                        <span class="flex items-center gap-2">
                          <span class="size-2 rounded-full" [class]="category.accent.dot"></span>
                          <span class="truncate text-sm font-medium text-slate-600">{{ category.name }}</span>
                        </span>
                        <span class="mt-3 flex items-baseline gap-1.5">
                          <span class="text-3xl font-semibold tabular-nums tracking-tight text-slate-900">{{ category.count }}</span>
                          <span class="text-sm text-slate-500">{{ category.count === 1 ? 'email' : 'emails' }}</span>
                        </span>
                        <span class="mt-4 block h-1.5 overflow-hidden rounded-full bg-slate-100" aria-hidden="true">
                          <span class="block h-full rounded-full transition-all" [class]="category.accent.bar"
                            [style.width.%]="share(category.count, data)"></span>
                        </span>
                        <span class="mt-2 text-xs text-slate-500">{{ share(category.count, data) }}% of mailbox</span>
                      </button>
                    </li>
                  }
                </ul>
              </section>
            }
          </div>

          @if (selectedCategory(); as category) {
            <section class="card mt-8 overflow-hidden" aria-labelledby="category-emails-heading">
              <div class="flex flex-wrap items-center justify-between gap-3 border-b border-slate-100 px-5 py-4">
                <h2 class="flex items-center gap-2 font-semibold text-slate-900" id="category-emails-heading">
                  {{ category.name }} emails
                </h2>
                @if (emailPage(); as page) {
                  <span class="rounded-full bg-slate-100 px-2.5 py-0.5 text-xs font-medium tabular-nums text-slate-600">{{ page.totalCount }} total</span>
                }
              </div>
              @if (loadingEmails()) {
                <div class="space-y-3 p-5" role="status" aria-label="Loading emails">
                  @for (placeholder of [1, 2, 3]; track placeholder) {
                    <div class="h-10 animate-pulse rounded-lg bg-slate-100"></div>
                  }
                </div>
              } @else if (emailError()) {
                <div class="p-5">
                  <p class="alert-error" role="alert"><app-icon name="alert" class="mt-0.5" /> {{ emailError() }}</p>
                  <button type="button" class="btn-secondary mt-3" (click)="loadEmails(emailPageNumber())">Try again</button>
                </div>
              } @else if (emailPage(); as page) {
                @if (page.emails.length === 0) {
                  <p class="px-5 py-10 text-center text-sm text-slate-500" role="status">No emails in this category on this page.</p>
                } @else {
                  <div class="overflow-x-auto">
                    <table class="w-full table-fixed text-left text-sm">
                      <thead class="bg-slate-50/80 text-xs font-medium uppercase tracking-wide text-slate-500">
                        <tr>
                          <th scope="col" class="px-5 py-3">Subject</th>
                          <th scope="col" class="hidden w-64 px-5 py-3 md:table-cell">From</th>
                          <th scope="col" class="w-36 whitespace-nowrap px-5 py-3 text-right sm:w-44">Received</th>
                        </tr>
                      </thead>
                      <tbody class="divide-y divide-slate-100">
                        @for (email of page.emails; track email.id) {
                          <tr class="align-top transition hover:bg-slate-50/70" [attr.data-email-id]="email.id">
                            <td class="px-5 py-4">
                              <p class="truncate font-medium text-slate-900">{{ email.subject || '(No subject)' }}</p>
                              <p class="mt-0.5 truncate text-xs text-slate-500 md:hidden">{{ email.sender }}</p>
                              <p class="mt-1 break-words text-slate-500"
                                [class.line-clamp-2]="!expandedEmailIds().has(email.id)"
                                [class.whitespace-pre-wrap]="expandedEmailIds().has(email.id)"
                                [id]="'email-body-' + email.id">{{ expandedEmailIds().has(email.id) ? email.textBody : email.preview }}</p>
                              @if (canExpand(email)) {
                                <button type="button" class="mt-1.5 inline-flex items-center gap-1 text-xs font-medium text-indigo-600 hover:text-indigo-500"
                                  [attr.aria-expanded]="expandedEmailIds().has(email.id)"
                                  [attr.aria-controls]="'email-body-' + email.id"
                                  (click)="toggleEmail(email.id)">
                                  {{ expandedEmailIds().has(email.id) ? 'Show less' : 'Show more' }}
                                </button>
                              }
                            </td>
                            <td class="hidden truncate px-5 py-4 text-slate-600 md:table-cell" [title]="email.sender">{{ email.sender }}</td>
                            <td class="whitespace-nowrap px-5 py-4 text-right text-slate-500">
                              <time [attr.datetime]="email.receivedAt" [title]="email.receivedAt | date:'full'">{{ email.receivedAt | date:'MMM d, y, HH:mm' }}</time>
                            </td>
                          </tr>
                        }
                      </tbody>
                    </table>
                  </div>
                }
                <nav class="flex flex-wrap items-center justify-between gap-3 border-t border-slate-100 px-5 py-3" aria-label="Email pages">
                  <span class="text-sm text-slate-500">Page {{ emailPageNumber() }} of {{ totalPages() }}</span>
                  <div class="flex gap-2">
                    <button type="button" class="btn-secondary px-2.5" [disabled]="emailPageNumber() === 1"
                      (click)="loadEmails(emailPageNumber() - 1)"><app-icon name="chevron-left" /> Previous</button>
                    <button type="button" class="btn-secondary px-2.5" [disabled]="emailPageNumber() >= totalPages()"
                      (click)="loadEmails(emailPageNumber() + 1)">Next <app-icon name="chevron-right" /></button>
                  </div>
                </nav>
              }
            </section>
          } @else {
            <p class="mt-8 rounded-2xl border border-dashed border-slate-200 px-6 py-8 text-center text-sm text-slate-500">
              Select a category card to see its emails.
            </p>
          }
        }
      }
    </section>
  `,
})
export class Dashboard implements OnInit, OnDestroy {
  private readonly mailboxApi = inject(MailboxApiService);
  private readonly dashboardApi = inject(DashboardApiService);
  private readonly categoryApi = inject(CategoryApiService);
  private readonly session = inject(MailboxSessionService);
  protected readonly jobs = inject(MailboxJobsService);
  private readonly destroyRef = inject(DestroyRef);

  mailboxes = signal<Mailbox[]>([]);
  dashboard = signal<MailboxCategoryDashboard | null>(null);
  groups = signal<CategoryGroup[]>([]);
  loadingMailboxes = signal(true);
  loadingDashboard = signal(false);
  errorMessage = signal('');
  selectedCategory = signal<MailboxCategoryCount | null>(null);
  emailPage = signal<EmailPageWithPreviews | null>(null);
  expandedEmailIds = signal<ReadonlySet<string>>(new Set());
  emailPageNumber = signal(1);
  loadingEmails = signal(false);
  emailError = signal('');
  selectedMailboxId = '';

  readonly sections = computed<CategorySection[]>(() => {
    const data = this.dashboard();
    if (!data) return [];
    const remaining = new Map(data.categories.map((category) => [category.categoryId, category]));
    const order = data.categories.map((category) => category.categoryId);
    const card = (category: MailboxCategoryCount): CategoryCard =>
      ({ ...category, accent: accentAt(order.indexOf(category.categoryId)) });
    const sections: CategorySection[] = [];
    for (const group of [...this.groups()].sort((a, b) => a.name.localeCompare(b.name))) {
      const categories = group.categories
        .map((category) => remaining.get(category.id))
        .filter((category): category is MailboxCategoryCount => !!category)
        .sort((a, b) => b.count - a.count || a.name.localeCompare(b.name));
      categories.forEach((category) => remaining.delete(category.categoryId));
      if (categories.length) sections.push({ id: group.id, name: group.name, categories: categories.map(card) });
    }
    if (remaining.size) {
      sections.push({
        id: 'ungrouped',
        name: sections.length ? 'Other categories' : null,
        categories: data.categories.filter((category) => remaining.has(category.categoryId)).map(card),
      });
    }
    return sections;
  });

  private dashboardRequest: Subscription | null = null;
  private emailRequest: Subscription | null = null;

  constructor() {
    let seenRuns = this.jobs.completedRuns();
    effect(() => {
      const runs = this.jobs.completedRuns();
      if (runs === seenRuns) return;
      seenRuns = runs;
      untracked(() => this.refresh());
    });
  }

  ngOnInit(): void {
    const id = this.session.mailboxId();
    if (!id) {
      this.loadingMailboxes.set(false);
      return;
    }
    this.mailboxApi.getMailbox(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (mailbox) => {
        this.mailboxes.set([mailbox]);
        if (this.session.mailboxId() === mailbox.id) this.session.mailboxName.set(mailbox.name);
        this.loadingMailboxes.set(false);
        this.selectMailbox(mailbox.id);
      },
      error: (error: unknown) => {
        this.loadingMailboxes.set(false);
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to load mailboxes.'));
      },
    });
  }

  ngOnDestroy(): void {
    this.dashboardRequest?.unsubscribe();
    this.emailRequest?.unsubscribe();
  }

  selectMailbox(mailboxId: string): void {
    this.selectedMailboxId = mailboxId;
    this.emailRequest?.unsubscribe();
    this.emailRequest = null;
    this.selectedCategory.set(null);
    this.emailPage.set(null);
    this.expandedEmailIds.set(new Set());
    this.loadingEmails.set(false);
    this.emailError.set('');
    this.dashboard.set(null);
    this.groups.set([]);
    this.errorMessage.set('');
    this.loadDashboard(true);
  }

  selectCategory(category: MailboxCategoryCount): void {
    this.selectedCategory.set(category);
    this.loadEmails(1);
  }

  loadEmails(page: number): void {
    const category = this.selectedCategory();
    if (!category || !this.selectedMailboxId) {
      return;
    }
    const credentials = this.session.credentialsFor(this.selectedMailboxId);
    if (!credentials) {
      this.emailError.set('Unlock the mailbox to view its emails.');
      return;
    }

    this.emailRequest?.unsubscribe();
    this.emailPageNumber.set(page);
    this.emailPage.set(null);
    this.expandedEmailIds.set(new Set());
    this.emailError.set('');
    this.loadingEmails.set(true);
    this.emailRequest = this.dashboardApi.getCategoryEmails(this.selectedMailboxId, category.categoryId, page, credentials.password)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (result) => {
          this.emailPage.set({
            totalCount: result.totalCount,
            emails: result.emails.map((email) => ({ ...email, preview: emailPreview(email.textBody) })),
          });
          this.loadingEmails.set(false);
        },
        error: (error: unknown) => {
          this.loadingEmails.set(false);
          this.emailError.set(getApiErrorMessage(error, 'Unable to load category emails.'));
        },
      });
  }

  toggleEmail(emailId: string): void {
    this.expandedEmailIds.update((ids) => {
      const updated = new Set(ids);
      if (updated.has(emailId)) {
        updated.delete(emailId);
      } else {
        updated.add(emailId);
      }
      return updated;
    });
  }

  totalPages(): number {
    return Math.max(1, Math.ceil((this.emailPage()?.totalCount ?? 0) / pageSize));
  }

  canExpand(email: EmailWithPreview): boolean {
    return email.preview !== email.textBody || email.textBody.length > 120 || /\n/.test(email.textBody.trim());
  }

  selectedMailboxName(): string {
    return this.mailboxes().find((mailbox) => mailbox.id === this.selectedMailboxId)?.name
      ?? 'Mailbox';
  }

  hasCategoryLabels(dashboard: MailboxCategoryDashboard): boolean {
    return dashboard.categories.some((category) => category.count > 0);
  }

  share(count: number, dashboard: MailboxCategoryDashboard): number {
    return dashboard.totalEmails === 0 ? 0 : Math.min(100, Math.round((count / dashboard.totalEmails) * 100));
  }

  private refresh(): void {
    if (!this.selectedMailboxId) return;
    this.loadDashboard(false);
    const category = this.selectedCategory();
    if (category) this.loadEmails(this.emailPageNumber());
  }

  private loadDashboard(showLoading: boolean): void {
    const mailboxId = this.selectedMailboxId;
    this.dashboardRequest?.unsubscribe();
    this.dashboardRequest = null;
    if (!mailboxId) {
      this.loadingDashboard.set(false);
      return;
    }

    this.loadingDashboard.set(showLoading);
    const subscription = new Subscription();
    subscription.add(this.dashboardApi.getMailboxCategories(mailboxId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (dashboard) => {
          this.dashboard.set(dashboard);
          this.syncSelectedCategory(dashboard);
          this.loadingDashboard.set(false);
        },
        error: (error: unknown) => {
          this.loadingDashboard.set(false);
          this.errorMessage.set(getApiErrorMessage(error, 'Unable to load category counts.'));
        },
      }));
    subscription.add(this.categoryApi.listGroups()
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (groups) => this.groups.set(groups),
        error: () => this.groups.set([]),
      }));
    this.dashboardRequest = subscription;
  }

  private syncSelectedCategory(dashboard: MailboxCategoryDashboard): void {
    const selected = this.selectedCategory();
    if (!selected) return;
    this.selectedCategory.set(dashboard.categories.find((category) => category.categoryId === selected.categoryId) ?? null);
  }
}
