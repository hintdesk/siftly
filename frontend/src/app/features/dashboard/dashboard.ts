import { Component, DestroyRef, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { DatePipe } from '@angular/common';
import { FormsModule } from '@angular/forms';
import { Subscription } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { getApiErrorMessage } from '../../core/api/api-error';
import {
  CategoryEmail, DashboardApiService, MailboxCategoryCount, MailboxCategoryDashboard,
} from '../../core/api/dashboard-api.service';
import { Mailbox, MailboxApiService } from '../../core/api/mailbox-api.service';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';

interface EmailWithPreview extends CategoryEmail {
  preview: string;
}

interface EmailPageWithPreviews {
  totalCount: number;
  emails: EmailWithPreview[];
}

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
  imports: [DatePipe, FormsModule],
  selector: 'app-dashboard',
  template: `
    <section class="mx-auto max-w-6xl px-5 py-10 sm:px-8">
      <div>
        <p class="text-sm font-semibold text-teal-700">Mailbox intelligence</p>
        <h1 class="mt-2 text-3xl font-semibold tracking-tight text-slate-950">Category dashboard</h1>
        <p class="mt-3 max-w-2xl text-slate-600">
          See how this mailbox's messages are classified.
        </p>
      </div>

      @if (errorMessage()) {
        <p class="mt-6 rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700" role="alert">
          {{ errorMessage() }}
        </p>
      }

      @if (loadingMailboxes()) {
        <p class="mt-6 text-sm text-slate-600" role="status">Loading mailboxes…</p>
      } @else if (mailboxes().length === 0) {
        <p class="mt-6 rounded-2xl border border-dashed border-slate-300 p-8 text-center text-slate-600">
          Connect a mailbox before viewing its dashboard.
        </p>
      } @else if (selectedMailboxId && loadingDashboard()) {
        <p class="mt-6 text-sm text-slate-600" role="status">Loading category counts…</p>
      } @else if (dashboard(); as data) {
        <section class="mt-8 rounded-2xl border border-slate-200 bg-white p-6 shadow-sm sm:p-8"
          aria-labelledby="category-counts-heading">
          <div class="flex flex-wrap items-end justify-between gap-3">
            <div>
              <h2 class="text-xl font-semibold text-slate-950" id="category-counts-heading">
                {{ selectedMailboxName() }} category counts
              </h2>
              <p class="mt-1 text-sm text-slate-600">{{ data.totalEmails }} emails in this mailbox</p>
            </div>
          </div>

          @if (!hasCategoryLabels(data)) {
            <p class="mt-8 rounded-xl bg-slate-50 px-5 py-8 text-center text-slate-600" role="status">
              No classified emails yet. Sync this mailbox to populate category counts.
            </p>
          } @else {
            <ul class="mt-8 space-y-5" aria-label="Category email counts">
              @for (category of data.categories; track category.categoryId) {
                <li>
                  <button type="button"
                    class="mb-2 flex w-full items-center justify-between gap-4 rounded text-left hover:text-teal-700 focus-visible:outline-2 focus-visible:outline-teal-600"
                    [attr.aria-pressed]="selectedCategory()?.categoryId === category.categoryId"
                    (click)="selectCategory(category)">
                    <span class="font-medium text-slate-800">{{ category.name }}</span>
                    <span class="text-sm tabular-nums text-slate-600">
                      {{ category.count }} {{ category.count === 1 ? 'email' : 'emails' }}
                    </span>
                  </button>
                  <div class="h-3 overflow-hidden rounded-full bg-slate-100" aria-hidden="true">
                    <div class="h-full rounded-full bg-teal-600 transition-all"
                      [style.width.%]="barWidth(category.count, data)"></div>
                  </div>
                </li>
              }
            </ul>
          }
        </section>
        @if (selectedCategory(); as category) {
          <section class="mt-6 rounded-2xl border border-slate-200 bg-white p-6 shadow-sm sm:p-8"
            aria-labelledby="category-emails-heading">
            <h2 class="text-xl font-semibold text-slate-950" id="category-emails-heading">
              {{ category.name }} emails
            </h2>
            @if (loadingEmails()) {
              <p class="mt-5 text-sm text-slate-600" role="status">Loading emails…</p>
            } @else if (emailError()) {
              <p class="mt-5 text-sm text-rose-700" role="alert">{{ emailError() }}</p>
              <button type="button" class="mt-3 text-sm font-medium text-teal-700 underline"
                (click)="loadEmails(emailPageNumber())">Try again</button>
            } @else if (emailPage(); as page) {
              @if (page.emails.length === 0) {
                <p class="mt-5 text-sm text-slate-600" role="status">No emails in this category on this page.</p>
              } @else {
                <ul class="mt-5 divide-y divide-slate-200">
                  @for (email of page.emails; track email.id) {
                    <li class="py-5 first:pt-0">
                      <div class="flex flex-wrap justify-between gap-2">
                        <h3 class="font-semibold text-slate-950">{{ email.subject || '(No subject)' }}</h3>
                        <time class="text-sm text-slate-600" [attr.datetime]="email.receivedAt">
                          {{ email.receivedAt | date:'medium' }}
                        </time>
                      </div>
                      <p class="mt-1 break-all text-sm text-slate-600">{{ email.sender }}</p>
                      <p class="mt-3 whitespace-pre-wrap break-words text-sm text-slate-800"
                        [id]="'email-body-' + email.id">{{ expandedEmailIds().has(email.id) ? email.textBody : email.preview }}</p>
                      @if (email.preview !== email.textBody) {
                        <button type="button" class="mt-2 text-sm font-medium text-teal-700 underline"
                          [attr.aria-expanded]="expandedEmailIds().has(email.id)"
                          [attr.aria-controls]="'email-body-' + email.id"
                          (click)="toggleEmail(email.id)">
                          {{ expandedEmailIds().has(email.id) ? 'Show less' : 'Show more' }}
                        </button>
                      }
                    </li>
                  }
                </ul>
              }
              <nav class="mt-5 flex items-center justify-between gap-4" aria-label="Email pages">
                <button type="button" class="rounded-lg border border-slate-300 px-3 py-2 text-sm disabled:opacity-40"
                  [disabled]="emailPageNumber() === 1" (click)="loadEmails(emailPageNumber() - 1)">Previous</button>
                <span class="text-sm text-slate-600">Page {{ emailPageNumber() }} of {{ totalPages() }}</span>
                <button type="button" class="rounded-lg border border-slate-300 px-3 py-2 text-sm disabled:opacity-40"
                  [disabled]="emailPageNumber() >= totalPages()" (click)="loadEmails(emailPageNumber() + 1)">Next</button>
              </nav>
            }
          </section>
        }
      }
    </section>
  `,
})
export class Dashboard implements OnInit, OnDestroy {
  private readonly mailboxApi = inject(MailboxApiService);
  private readonly dashboardApi = inject(DashboardApiService);
  private readonly session = inject(MailboxSessionService);
  private readonly destroyRef = inject(DestroyRef);

  mailboxes = signal<Mailbox[]>([]);
  dashboard = signal<MailboxCategoryDashboard | null>(null);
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

  private dashboardRequest: Subscription | null = null;
  private emailRequest: Subscription | null = null;

  ngOnInit(): void {
    const id = this.session.mailboxId();
    if (!id) {
      this.loadingMailboxes.set(false);
      return;
    }
    this.mailboxApi.getMailbox(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (mailbox) => {
        this.mailboxes.set([mailbox]);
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
    this.dashboardRequest?.unsubscribe();
    this.dashboardRequest = null;
    this.emailRequest?.unsubscribe();
    this.emailRequest = null;
    this.selectedCategory.set(null);
    this.emailPage.set(null);
    this.expandedEmailIds.set(new Set());
    this.loadingEmails.set(false);
    this.emailError.set('');
    this.dashboard.set(null);
    this.errorMessage.set('');
    if (!mailboxId) {
      this.loadingDashboard.set(false);
      return;
    }

    this.loadingDashboard.set(true);
    this.dashboardRequest = this.dashboardApi.getMailboxCategories(mailboxId)
      .pipe(takeUntilDestroyed(this.destroyRef))
      .subscribe({
        next: (dashboard) => {
          this.dashboard.set(dashboard);
          this.loadingDashboard.set(false);
        },
        error: (error: unknown) => {
          this.loadingDashboard.set(false);
          this.errorMessage.set(getApiErrorMessage(error, 'Unable to load category counts.'));
        },
      });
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

    this.emailRequest?.unsubscribe();
    this.emailPageNumber.set(page);
    this.emailPage.set(null);
    this.expandedEmailIds.set(new Set());
    this.emailError.set('');
    this.loadingEmails.set(true);
    this.emailRequest = this.dashboardApi.getCategoryEmails(this.selectedMailboxId, category.categoryId, page)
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
    return Math.max(1, Math.ceil((this.emailPage()?.totalCount ?? 0) / 10));
  }

  selectedMailboxName(): string {
    return this.mailboxes().find((mailbox) => mailbox.id === this.selectedMailboxId)?.name
      ?? 'Mailbox';
  }

  hasCategoryLabels(dashboard: MailboxCategoryDashboard): boolean {
    return dashboard.categories.some((category) => category.count > 0);
  }

  barWidth(count: number, dashboard: MailboxCategoryDashboard): number {
    const maxCount = Math.max(...dashboard.categories.map((category) => category.count), 0);
    return maxCount === 0 ? 0 : Math.round((count / maxCount) * 100);
  }
}
