import { Component, DestroyRef, OnDestroy, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { Subscription } from 'rxjs';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { getApiErrorMessage } from '../../core/api/api-error';
import { DashboardApiService, MailboxCategoryDashboard } from '../../core/api/dashboard-api.service';
import { Mailbox, MailboxApiService } from '../../core/api/mailbox-api.service';

@Component({
  imports: [FormsModule],
  selector: 'app-dashboard',
  template: `
    <section class="mx-auto max-w-6xl px-5 py-10 sm:px-8">
      <div>
        <p class="text-sm font-semibold text-teal-700">Mailbox intelligence</p>
        <h1 class="mt-2 text-3xl font-semibold tracking-tight text-slate-950">Category dashboard</h1>
        <p class="mt-3 max-w-2xl text-slate-600">
          Select one of your mailboxes to see how its messages are classified.
        </p>
      </div>

      @if (errorMessage()) {
        <p class="mt-6 rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700" role="alert">
          {{ errorMessage() }}
        </p>
      }

      <div class="mt-8 max-w-xl">
        <label class="mb-2 block text-sm font-medium text-slate-800" for="dashboard-mailbox">
          Mailbox
        </label>
        <select
          class="w-full rounded-xl border border-slate-300 bg-white px-4 py-3 text-slate-950 focus:border-teal-600 focus:outline-none focus:ring-4 focus:ring-teal-600/10"
          id="dashboard-mailbox"
          name="mailboxId"
          [(ngModel)]="selectedMailboxId"
          (ngModelChange)="selectMailbox($event)"
          [disabled]="loadingMailboxes() || mailboxes().length === 0"
        >
          <option value="">Select a mailbox</option>
          @for (mailbox of mailboxes(); track mailbox.id) {
            <option [value]="mailbox.id">{{ mailbox.name }}</option>
          }
        </select>
      </div>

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
                  <div class="mb-2 flex items-center justify-between gap-4">
                    <span class="font-medium text-slate-800">{{ category.name }}</span>
                    <span class="text-sm tabular-nums text-slate-600">
                      {{ category.count }} {{ category.count === 1 ? 'email' : 'emails' }}
                    </span>
                  </div>
                  <div class="h-3 overflow-hidden rounded-full bg-slate-100" aria-hidden="true">
                    <div class="h-full rounded-full bg-teal-600 transition-all"
                      [style.width.%]="barWidth(category.count, data)"></div>
                  </div>
                </li>
              }
            </ul>
          }
        </section>
      }
    </section>
  `,
})
export class Dashboard implements OnInit, OnDestroy {
  private readonly mailboxApi = inject(MailboxApiService);
  private readonly dashboardApi = inject(DashboardApiService);
  private readonly destroyRef = inject(DestroyRef);

  mailboxes = signal<Mailbox[]>([]);
  dashboard = signal<MailboxCategoryDashboard | null>(null);
  loadingMailboxes = signal(true);
  loadingDashboard = signal(false);
  errorMessage = signal('');
  selectedMailboxId = '';

  private dashboardRequest: Subscription | null = null;

  ngOnInit(): void {
    this.mailboxApi.listMailboxes().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (mailboxes) => {
        this.mailboxes.set(mailboxes);
        this.loadingMailboxes.set(false);
      },
      error: (error: unknown) => {
        this.loadingMailboxes.set(false);
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to load mailboxes.'));
      },
    });
  }

  ngOnDestroy(): void {
    this.dashboardRequest?.unsubscribe();
  }

  selectMailbox(mailboxId: string): void {
    this.selectedMailboxId = mailboxId;
    this.dashboardRequest?.unsubscribe();
    this.dashboardRequest = null;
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
