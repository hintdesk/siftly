import { Component, OnInit, inject, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { CategoryApiService, CategoryGroup } from '../../core/api/category-api.service';
import { getApiErrorMessage } from '../../core/api/api-error';
import { Mailbox, MailboxApiService } from '../../core/api/mailbox-api.service';
import { SyncJob, SyncJobStatus } from '../../core/api/jobs-api.service';
import { JobStatus } from '../jobs/job-status';

@Component({
  imports: [FormsModule, JobStatus],
  selector: 'app-mailboxes',
  template: `
    <section class="mx-auto max-w-6xl px-5 py-10 sm:px-8">
      <div>
        <p class="text-sm font-semibold text-teal-700">Your mail</p>
        <h1 class="mt-2 text-3xl font-semibold tracking-tight text-slate-950">Mailboxes</h1>
        <p class="mt-3 max-w-2xl text-slate-600">
          Connect an IMAP inbox. The initial import and later syncs run in the background.
        </p>
      </div>

      @if (errorMessage()) {
        <p class="mt-6 rounded-xl bg-rose-50 px-4 py-3 text-sm text-rose-700" role="alert">
          {{ errorMessage() }}
        </p>
      }
      @if (successMessage()) {
        <p class="mt-6 rounded-xl bg-emerald-50 px-4 py-3 text-sm text-emerald-800" role="status">
          {{ successMessage() }}
        </p>
      }

      <div class="mt-8 grid gap-8 lg:grid-cols-[minmax(0,1.25fr)_minmax(19rem,0.75fr)]">
        <section>
          <h2 class="text-lg font-semibold text-slate-950">Connected mailboxes</h2>
          @if (loading()) {
            <p class="mt-4 text-sm text-slate-600" role="status">Loading mailboxes…</p>
          } @else if (mailboxes().length === 0) {
            <p class="mt-4 rounded-2xl border border-dashed border-slate-300 p-8 text-center text-slate-600">
              No mailboxes connected yet.
            </p>
          } @else {
            <div class="mt-4 space-y-4">
              @for (mailbox of mailboxes(); track mailbox.id) {
                <article class="rounded-2xl border border-slate-200 bg-white p-5 shadow-sm">
                  <div class="flex flex-wrap items-start justify-between gap-4">
                    <div>
                      <h3 class="font-semibold text-slate-950">{{ mailbox.name }}</h3>
                      <p class="mt-1 text-sm text-slate-600">{{ mailbox.username }} · {{ mailbox.host }}:{{ mailbox.port }}</p>
                    </div>
                    <div class="flex flex-wrap gap-2">
                      <button class="rounded-lg border border-slate-300 px-3 py-2 text-sm font-medium text-slate-700 hover:bg-slate-50 disabled:cursor-not-allowed disabled:opacity-50"
                        type="button" [disabled]="isBusy(mailbox.id)" (click)="syncMailbox(mailbox.id)">Sync</button>
                      <button class="rounded-lg border border-teal-200 px-3 py-2 text-sm font-medium text-teal-800 hover:bg-teal-50 disabled:cursor-not-allowed disabled:opacity-50"
                        type="button" [disabled]="isBusy(mailbox.id)" (click)="resyncAll(mailbox.id)">Resync all</button>
                    </div>
                  </div>

                  <div class="mt-5">
                    <h4 class="text-xs font-semibold uppercase tracking-wide text-slate-500">Assigned groups</h4>
                    @if (groups().length === 0) {
                      <p class="mt-2 text-sm text-slate-500">Create a category group to classify this mailbox.</p>
                    } @else {
                      <div class="mt-2 flex flex-wrap gap-x-5 gap-y-2">
                        @for (group of groups(); track group.id) {
                          <label class="inline-flex items-center gap-2 text-sm text-slate-700">
                            <input type="checkbox" class="rounded border-slate-300 text-teal-700 focus:ring-teal-600"
                              [checked]="mailbox.categoryGroupIds.includes(group.id)"
                              [disabled]="isBusy(mailbox.id) || isAssignmentPending(mailbox.id, group.id)"
                              (change)="changeAssignment(mailbox, group.id, $event)" />
                            {{ group.name }}
                          </label>
                        }
                      </div>
                    }
                  </div>

                  @if (jobIdForMailbox(mailbox.id); as jobId) {
                    <app-job-status [jobId]="jobId" (statusChange)="onJobStatus(mailbox.id, $event)" />
                  }
                </article>
              }
            </div>
          }
        </section>

        <section class="h-fit rounded-2xl border border-slate-200 bg-white p-6 shadow-sm">
          <h2 class="text-lg font-semibold text-slate-950">Connect mailbox</h2>
          <p class="mt-2 text-sm leading-6 text-slate-600">Use an IMAP server with TLS enabled. Your password is encrypted before it is stored and is never shown again.</p>
          <form class="mt-5 space-y-4" (ngSubmit)="createMailbox()" #mailboxForm="ngForm">
            <div>
              <label class="mb-1.5 block text-sm font-medium text-slate-800" for="mailbox-name">Mailbox name</label>
              <input class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950" id="mailbox-name" name="name"
                required maxlength="120" [(ngModel)]="name" />
            </div>
            <div class="grid grid-cols-[minmax(0,1fr)_6rem] gap-3">
              <div>
                <label class="mb-1.5 block text-sm font-medium text-slate-800" for="imap-host">IMAP host</label>
                <input class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950" id="imap-host" name="host"
                  required maxlength="255" [(ngModel)]="host" placeholder="imap.example.com" />
              </div>
              <div>
                <label class="mb-1.5 block text-sm font-medium text-slate-800" for="imap-port">Port</label>
                <input class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950" id="imap-port" name="port"
                  type="number" min="1" max="65535" required [(ngModel)]="port" />
              </div>
            </div>
            <div>
              <label class="mb-1.5 block text-sm font-medium text-slate-800" for="imap-username">Username</label>
              <input class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950" id="imap-username" name="username"
                required maxlength="320" autocomplete="username" [(ngModel)]="username" />
            </div>
            <div>
              <label class="mb-1.5 block text-sm font-medium text-slate-800" for="imap-password">Mailbox password</label>
              <input class="w-full rounded-lg border border-slate-300 px-3 py-2.5 text-slate-950" id="imap-password" name="password"
                type="password" required maxlength="1024" autocomplete="new-password" [(ngModel)]="password" />
            </div>
            @if (groups().length > 0) {
              <fieldset>
                <legend class="mb-2 text-sm font-medium text-slate-800">Assign category groups</legend>
                <div class="space-y-2">
                  @for (group of groups(); track group.id) {
                    <label class="flex items-center gap-2 text-sm text-slate-700">
                      <input type="checkbox" class="rounded border-slate-300 text-teal-700 focus:ring-teal-600"
                        [checked]="selectedGroupIds.includes(group.id)" (change)="toggleCreateGroup(group.id, $event)" />
                      {{ group.name }}
                    </label>
                  }
                </div>
              </fieldset>
            }
            <button class="w-full rounded-lg bg-teal-700 px-4 py-2.5 font-semibold text-white hover:bg-teal-800 disabled:cursor-not-allowed disabled:opacity-60"
              type="submit" [disabled]="mailboxForm.invalid || creating()">
              {{ creating() ? 'Connecting…' : 'Connect and import' }}
            </button>
          </form>
        </section>
      </div>
    </section>
  `,
})
export class Mailboxes implements OnInit {
  private readonly mailboxApi = inject(MailboxApiService);
  private readonly categoryApi = inject(CategoryApiService);

  mailboxes = signal<Mailbox[]>([]);
  groups = signal<CategoryGroup[]>([]);
  loading = signal(true);
  creating = signal(false);
  errorMessage = signal('');
  successMessage = signal('');
  jobIdsByMailbox = signal<Record<string, string>>({});
  jobStatusByMailbox = signal<Record<string, SyncJob>>({});
  name = '';
  host = '';
  port = 993;
  username = '';
  password = '';
  selectedGroupIds: string[] = [];

  private readonly requestingMailboxIds = signal<string[]>([]);
  private readonly pendingAssignments = signal<string[]>([]);

  ngOnInit(): void {
    this.mailboxApi.listMailboxes().subscribe({
      next: (mailboxes) => {
        this.mailboxes.set(mailboxes);
        this.loading.set(false);
      },
      error: (error: unknown) => {
        this.loading.set(false);
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to load mailboxes.'));
      },
    });
    this.categoryApi.listGroups().subscribe({
      next: (groups) => this.groups.set(groups),
      error: (error: unknown) =>
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to load category groups.')),
    });
  }

  createMailbox(): void {
    if (this.creating()) {
      return;
    }

    const request = {
      name: this.name.trim(),
      host: this.host.trim(),
      port: this.port,
      username: this.username.trim(),
      password: this.password,
      categoryGroupIds: [...this.selectedGroupIds],
    };
    if (!request.name || !request.host || !request.username || !request.password) {
      return;
    }

    this.errorMessage.set('');
    this.successMessage.set('');
    this.creating.set(true);
    this.password = '';
    this.mailboxApi.createMailbox(request).subscribe({
      next: (created) => {
        this.mailboxes.update((mailboxes) =>
          [...mailboxes, created.mailbox].sort((left, right) => left.name.localeCompare(right.name)),
        );
        this.name = '';
        this.host = '';
        this.port = 993;
        this.username = '';
        this.password = '';
        this.selectedGroupIds = [];
        this.creating.set(false);
        this.successMessage.set(`Mailbox ${created.mailbox.name} connected. Initial import is running in the background.`);
        this.trackJob(created.mailbox.id, created.initialJobId);
      },
      error: (error: unknown) => {
        this.creating.set(false);
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to connect to the mailbox.'));
      },
    });
  }

  toggleCreateGroup(groupId: string, event: Event): void {
    if (!(event.currentTarget instanceof HTMLInputElement)) {
      return;
    }

    this.selectedGroupIds = event.currentTarget.checked
      ? [...new Set([...this.selectedGroupIds, groupId])]
      : this.selectedGroupIds.filter((id) => id !== groupId);
  }

  changeAssignment(mailbox: Mailbox, groupId: string, event: Event): void {
    if (!(event.currentTarget instanceof HTMLInputElement) || this.isBusy(mailbox.id)) {
      return;
    }

    const shouldAssign = event.currentTarget.checked;
    const assignmentKey = `${mailbox.id}:${groupId}`;
    if (this.pendingAssignments().includes(assignmentKey)) {
      return;
    }

    this.pendingAssignments.update((keys) => [...keys, assignmentKey]);
    this.errorMessage.set('');
    const request = shouldAssign
      ? this.categoryApi.assignGroupToMailbox(groupId, mailbox.id)
      : this.categoryApi.removeGroupFromMailbox(groupId, mailbox.id);
    request.subscribe({
      next: () => {
        this.mailboxes.update((mailboxes) => mailboxes.map((item) =>
          item.id === mailbox.id
            ? {
                ...item,
                categoryGroupIds: shouldAssign
                  ? [...new Set([...item.categoryGroupIds, groupId])]
                  : item.categoryGroupIds.filter((id) => id !== groupId),
              }
            : item,
        ));
        this.finishAssignment(assignmentKey);
      },
      error: (error: unknown) => {
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to update mailbox groups.'));
        this.finishAssignment(assignmentKey);
      },
    });
  }

  syncMailbox(mailboxId: string): void {
    this.startJob(mailboxId, () => this.mailboxApi.sync(mailboxId));
  }

  resyncAll(mailboxId: string): void {
    this.startJob(mailboxId, () => this.mailboxApi.resyncAll(mailboxId));
  }

  onJobStatus(mailboxId: string, job: SyncJob): void {
    this.jobStatusByMailbox.update((statuses) => ({ ...statuses, [mailboxId]: job }));
  }

  isBusy(mailboxId: string): boolean {
    if (this.requestingMailboxIds().includes(mailboxId)) {
      return true;
    }

    const jobId = this.jobIdsByMailbox()[mailboxId];
    if (!jobId) {
      return false;
    }

    const job = this.jobStatusByMailbox()[mailboxId];
    return !job || job.status === SyncJobStatus.Queued || job.status === SyncJobStatus.Running;
  }

  jobIdForMailbox(mailboxId: string): string | null {
    return this.jobIdsByMailbox()[mailboxId] ?? null;
  }

  isAssignmentPending(mailboxId: string, groupId: string): boolean {
    return this.pendingAssignments().includes(`${mailboxId}:${groupId}`);
  }

  private startJob(
    mailboxId: string,
    enqueue: () => ReturnType<MailboxApiService['sync']>,
  ): void {
    if (this.isBusy(mailboxId)) {
      return;
    }

    this.errorMessage.set('');
    this.requestingMailboxIds.update((ids) => [...new Set([...ids, mailboxId])]);
    enqueue().subscribe({
      next: ({ jobId }) => {
        this.trackJob(mailboxId, jobId);
        this.finishJobRequest(mailboxId);
      },
      error: (error: unknown) => {
        this.finishJobRequest(mailboxId);
        this.errorMessage.set(getApiErrorMessage(error, 'Unable to start the mailbox job.'));
      },
    });
  }

  private trackJob(mailboxId: string, jobId: string): void {
    this.jobIdsByMailbox.update((jobIds) => ({ ...jobIds, [mailboxId]: jobId }));
    this.jobStatusByMailbox.update((statuses) => {
      const next = { ...statuses };
      delete next[mailboxId];
      return next;
    });
  }

  private finishAssignment(assignmentKey: string): void {
    this.pendingAssignments.update((keys) => keys.filter((key) => key !== assignmentKey));
  }

  private finishJobRequest(mailboxId: string): void {
    this.requestingMailboxIds.update((ids) => ids.filter((id) => id !== mailboxId));
  }
}
