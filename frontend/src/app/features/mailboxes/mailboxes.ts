import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { CategoryApiService, CategoryGroup } from '../../core/api/category-api.service';
import { getApiErrorMessage } from '../../core/api/api-error';
import { Mailbox, MailboxApiService, PublicMailbox } from '../../core/api/mailbox-api.service';
import { SyncJob, SyncJobStatus } from '../../core/api/jobs-api.service';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { JobStatus } from '../jobs/job-status';

@Component({
  imports: [FormsModule],
  selector: 'app-mailboxes',
  template: `
    <section class="mx-auto max-w-6xl px-5 py-10 sm:px-8">
      <h1 class="text-3xl font-semibold">Mailboxes</h1>
      <p class="mt-3 text-slate-600">Choose a mailbox to unlock, or connect a new one.</p>
      @if (session.expired()) {
        <p role="alert" class="mt-5 text-rose-700">Your mailbox session expired. Unlock it again.</p>
      }
      @if (errorMessage()) { <p role="alert" class="mt-5 text-rose-700">{{ errorMessage() }}</p> }
      <div class="mt-8 grid gap-8 lg:grid-cols-2">
        <section>
          <h2 class="text-lg font-semibold">Configured mailboxes</h2>
          @if (loading()) { <p role="status">Loading mailboxes…</p> }
          @else if (!mailboxes().length) { <p class="mt-4 text-slate-600">No mailboxes connected yet.</p> }
          @for (mailbox of mailboxes(); track mailbox.id) {
            <button type="button" class="mt-3 block w-full rounded-xl border border-slate-200 bg-white p-4 text-left"
              [disabled]="busy()" (click)="selectMailbox(mailbox.id)">{{ mailbox.name }}</button>
          }
          @if (selectedMailboxId) {
            <form class="mt-5 space-y-3" (ngSubmit)="unlock()" #unlockForm="ngForm">
              <label for="unlock-password" class="block text-sm font-medium">IMAP password</label>
              <input id="unlock-password" name="unlockPassword" type="password" autocomplete="off" required
                class="w-full rounded-lg border border-slate-300 p-2" [(ngModel)]="unlockPassword" />
              <button type="submit" [disabled]="unlockForm.invalid || busy()" class="rounded-lg bg-teal-700 px-4 py-2 text-white">Unlock mailbox</button>
            </form>
          }
        </section>
        <section class="rounded-2xl border border-slate-200 bg-white p-6">
          <h2 class="text-lg font-semibold">Connect mailbox</h2>
          <p class="mt-2 text-sm text-slate-600">Your password stays in this tab's memory and is lost when the tab closes or refreshes.</p>
          <form class="mt-5 space-y-4" (ngSubmit)="createMailbox()" #createForm="ngForm">
            <label class="block">Mailbox name
              <input name="name" required maxlength="120" [(ngModel)]="name" class="mt-1 block w-full rounded-lg border border-slate-300 p-2" /></label>
            <label class="block">IMAP host
              <input name="host" required maxlength="255" [(ngModel)]="host" class="mt-1 block w-full rounded-lg border border-slate-300 p-2" /></label>
            <label class="block">Port
              <input name="port" type="number" min="1" max="65535" required [(ngModel)]="port" class="mt-1 block w-full rounded-lg border border-slate-300 p-2" /></label>
            <label class="block">Username
              <input name="username" required maxlength="320" [(ngModel)]="username" class="mt-1 block w-full rounded-lg border border-slate-300 p-2" /></label>
            <label class="block">IMAP password
              <input name="password" type="password" autocomplete="off" required maxlength="1024" [(ngModel)]="password" class="mt-1 block w-full rounded-lg border border-slate-300 p-2" /></label>
            <button type="submit" [disabled]="createForm.invalid || busy()" class="rounded-lg bg-teal-700 px-4 py-2 text-white">Connect and import</button>
          </form>
        </section>
      </div>
    </section>
  `,
})
export class Mailboxes implements OnInit {
  private readonly api = inject(MailboxApiService);
  readonly session = inject(MailboxSessionService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  readonly mailboxes = signal<PublicMailbox[]>([]);
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly errorMessage = signal('');
  selectedMailboxId = '';
  unlockPassword = '';
  name = '';
  host = '';
  port = 993;
  username = '';
  password = '';

  ngOnInit(): void {
    this.api.listMailboxes().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (mailboxes) => { this.mailboxes.set(mailboxes); this.loading.set(false); },
      error: () => { this.loading.set(false); this.errorMessage.set('Unable to load mailboxes.'); },
    });
  }

  selectMailbox(id: string): void {
    if (this.busy()) return;
    this.session.lock();
    this.selectedMailboxId = id;
    this.unlockPassword = '';
    this.errorMessage.set('');
  }

  unlock(): void {
    if (this.busy() || !this.selectedMailboxId || !this.unlockPassword) return;
    const password = this.unlockPassword;
    this.unlockPassword = '';
    this.errorMessage.set('');
    this.busy.set(true);
    this.session.unlock(this.selectedMailboxId, password).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => { this.busy.set(false); void this.router.navigateByUrl('/mailbox'); },
      error: () => { this.busy.set(false); this.errorMessage.set('Unable to unlock the mailbox. Check the password and try again.'); },
    });
  }

  createMailbox(): void {
    if (this.busy() || !this.name.trim() || !this.host.trim() || !this.username.trim() || !this.password ||
        !Number.isInteger(this.port) || this.port < 1 || this.port > 65535) return;
    const request = { name: this.name.trim(), host: this.host.trim(), port: this.port,
      username: this.username.trim(), password: this.password, categoryGroupIds: [] };
    const generation = this.session.lock();
    this.password = '';
    this.errorMessage.set('');
    this.busy.set(true);
    this.api.createMailbox(request).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (created) => {
        try {
          this.session.establish(created.mailbox.id, request.password, created.token, generation);
          this.session.jobId.set(created.initialJobId);
          void this.router.navigateByUrl('/mailbox');
        } catch {
          this.errorMessage.set('Mailbox created, but the API did not return a session. Unlock it to continue.');
        }
        this.busy.set(false);
      },
      error: () => { this.busy.set(false); this.errorMessage.set('Unable to connect the mailbox. Check its settings and try again.'); },
    });
  }
}

@Component({
  selector: 'app-mailbox-workspace',
  imports: [FormsModule, JobStatus],
  template: `
    <section class="mx-auto max-w-5xl px-5 py-10 sm:px-8">
      @if (errorMessage()) { <p role="alert" class="mb-5 text-rose-700">{{ errorMessage() }}</p> }
      @if (mailbox(); as item) {
        <h1 class="text-3xl font-semibold">{{ item.name }}</h1>
        <p class="mt-2 text-slate-600">{{ item.username }} · {{ item.host }}:{{ item.port }}</p>
        <div class="mt-5 flex gap-3">
          <button type="button" [disabled]="busy() || saving() || editing() || confirmingDelete()" (click)="startJob(false)" class="rounded-lg border px-4 py-2">Sync</button>
          <button type="button" [disabled]="busy() || saving() || editing() || confirmingDelete()" (click)="startJob(true)" class="rounded-lg border px-4 py-2">Resync all</button>
        </div>
        @if (session.jobId(); as jobId) { <app-job-status [jobId]="jobId" (statusChange)="onJobStatus($event)" /> }
        <div class="mt-6 flex flex-wrap gap-3">
          <button id="edit-mailbox" type="button" class="rounded-lg border px-4 py-2"
            [disabled]="busy() || saving() || assigning() || editing() || confirmingDelete()" (click)="beginEdit()">Edit connection</button>
          <button id="delete-mailbox" type="button" class="rounded-lg border border-rose-300 px-4 py-2 text-rose-700"
            [disabled]="busy() || saving() || assigning() || editing() || confirmingDelete()" (click)="confirmingDelete.set(true)">Delete mailbox</button>
        </div>
        @if (editing()) {
          <form id="edit-mailbox-form" class="mt-5 max-w-xl space-y-3 rounded-xl border bg-white p-5"
            (ngSubmit)="saveMailbox()" #editForm="ngForm">
            <h2 class="text-lg font-semibold">Edit connection</h2>
            <p class="text-sm text-slate-600">The current tab's IMAP password will be used to validate the connection.</p>
            <label for="edit-name" class="block">Mailbox name</label>
            <input id="edit-name" name="editName" required maxlength="120" [(ngModel)]="editName" class="w-full rounded-lg border p-2" />
            <label for="edit-host" class="block">IMAP host</label>
            <input id="edit-host" name="editHost" required maxlength="255" [(ngModel)]="editHost" class="w-full rounded-lg border p-2" />
            <label for="edit-port" class="block">Port</label>
            <input id="edit-port" name="editPort" type="number" min="1" max="65535" required [(ngModel)]="editPort" class="w-full rounded-lg border p-2" />
            <label for="edit-username" class="block">Username</label>
            <input id="edit-username" name="editUsername" required maxlength="320" [(ngModel)]="editUsername" class="w-full rounded-lg border p-2" />
            <div class="flex gap-3">
              <button type="submit" [disabled]="editForm.invalid || saving()" class="rounded-lg bg-teal-700 px-4 py-2 text-white">Save connection</button>
              <button type="button" [disabled]="saving()" (click)="editing.set(false)" class="rounded-lg border px-4 py-2">Cancel</button>
            </div>
          </form>
        }
        @if (confirmingDelete()) {
          <section aria-label="Confirm mailbox deletion" class="mt-5 rounded-xl border border-rose-300 bg-rose-50 p-5">
            <p class="text-rose-900">Permanently delete this mailbox and its imported emails and categories? This cannot be undone.</p>
            <div class="mt-4 flex gap-3">
              <button id="confirm-delete-mailbox" type="button" [disabled]="saving()" (click)="deleteMailbox()"
                class="rounded-lg bg-rose-700 px-4 py-2 text-white">Permanently delete</button>
              <button type="button" [disabled]="saving()" (click)="confirmingDelete.set(false)" class="rounded-lg border px-4 py-2">Cancel</button>
            </div>
          </section>
        }
        <h2 class="mt-8 text-lg font-semibold">Assigned category groups</h2>
        @if (!groups().length) { <p class="mt-2 text-slate-600">Create a category group to classify this mailbox.</p> }
        @for (group of groups(); track group.id) {
          <label class="mt-3 flex items-center gap-2">
            <input type="checkbox" [checked]="item.categoryGroupIds.includes(group.id)" [disabled]="assigning() || saving() || editing() || confirmingDelete()"
              (change)="changeAssignment(group.id, $event)" /> {{ group.name }}
          </label>
        }
      } @else if (!errorMessage()) { <p role="status">Loading mailbox…</p> }
    </section>
  `,
})
export class MailboxWorkspace implements OnInit {
  private readonly api = inject(MailboxApiService);
  private readonly categories = inject(CategoryApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  readonly session = inject(MailboxSessionService);
  readonly mailbox = signal<Mailbox | null>(null);
  readonly groups = signal<CategoryGroup[]>([]);
  readonly errorMessage = signal('');
  readonly busy = signal(false);
  readonly assigning = signal(false);
  readonly saving = signal(false);
  readonly editing = signal(false);
  readonly confirmingDelete = signal(false);
  editName = '';
  editHost = '';
  editPort = 993;
  editUsername = '';

  ngOnInit(): void {
    const id = this.session.mailboxId();
    if (!id) return;
    this.busy.set(!!this.session.jobId());
    this.api.getMailbox(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (mailbox) => this.mailbox.set(mailbox),
      error: (error: unknown) => this.errorMessage.set(getApiErrorMessage(error, 'Unable to load mailbox.')),
    });
    this.categories.listGroups().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (groups) => this.groups.set(groups),
      error: (error: unknown) => this.errorMessage.set(getApiErrorMessage(error, 'Unable to load category groups.')),
    });
  }

  startJob(all: boolean): void {
    const id = this.session.mailboxId();
    const credentials = id && this.session.credentialsFor(id);
    if (!id || !credentials || this.busy() || this.saving() || this.editing() || this.confirmingDelete()) return;
    this.busy.set(true);
    this.errorMessage.set('');
    (all ? this.api.resyncAll(id, credentials.password) : this.api.sync(id, credentials.password))
      .pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: ({ jobId }) => this.session.jobId.set(jobId),
        error: () => { this.busy.set(false); this.errorMessage.set('Unable to start the mailbox job.'); },
      });
  }

  onJobStatus(job: SyncJob): void {
    this.busy.set(job.status === SyncJobStatus.Queued || job.status === SyncJobStatus.Running);
  }

  beginEdit(): void {
    const mailbox = this.mailbox();
    if (!mailbox || mailbox.id !== this.session.mailboxId() || this.busy() || this.saving() || this.assigning()) return;
    this.editName = mailbox.name;
    this.editHost = mailbox.host;
    this.editPort = mailbox.port;
    this.editUsername = mailbox.username;
    this.errorMessage.set('');
    this.editing.set(true);
  }

  saveMailbox(): void {
    const mailbox = this.mailbox();
    const credentials = mailbox && this.session.credentialsFor(mailbox.id);
    if (!mailbox || !credentials || !this.editing() || this.saving() || this.busy() || this.assigning() ||
        !this.editName.trim() || !this.editHost.trim() || !this.editUsername.trim() ||
        !Number.isInteger(this.editPort) || this.editPort < 1 || this.editPort > 65535) return;
    const version = this.session.version;
    const request = { name: this.editName.trim(), host: this.editHost.trim(), port: this.editPort,
      username: this.editUsername.trim(), password: credentials.password, categoryGroupIds: [...mailbox.categoryGroupIds] };
    this.saving.set(true);
    this.errorMessage.set('');
    this.api.updateMailbox(mailbox.id, request).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.saving.set(false);
        if (this.session.version !== version) return;
        this.mailbox.set({ ...mailbox, name: request.name, host: request.host, port: request.port, username: request.username });
        this.editing.set(false);
      },
      error: (error: unknown) => {
        this.saving.set(false);
        if (this.session.version === version) this.errorMessage.set(getApiErrorMessage(error, 'Unable to update the mailbox.'));
      },
    });
  }

  deleteMailbox(): void {
    const mailbox = this.mailbox();
    if (!mailbox || !this.session.credentialsFor(mailbox.id) || !this.confirmingDelete() ||
        this.saving() || this.busy() || this.assigning()) return;
    const version = this.session.version;
    this.saving.set(true);
    this.errorMessage.set('');
    this.api.deleteMailbox(mailbox.id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.saving.set(false);
        if (this.session.version !== version) return;
        this.session.lock();
        void this.router.navigateByUrl('/');
      },
      error: (error: unknown) => {
        this.saving.set(false);
        if (this.session.version === version) this.errorMessage.set(getApiErrorMessage(error, 'Unable to delete the mailbox.'));
      },
    });
  }

  changeAssignment(groupId: string, event: Event): void {
    const mailbox = this.mailbox();
    if (!mailbox || mailbox.id !== this.session.mailboxId() || this.assigning() || this.saving() ||
        this.editing() || this.confirmingDelete() || !(event.target instanceof HTMLInputElement)) return;
    const checked = event.target.checked;
    const input = event.target;
    this.assigning.set(true);
    this.errorMessage.set('');
    (checked ? this.categories.assignGroupToMailbox(groupId, mailbox.id)
      : this.categories.removeGroupFromMailbox(groupId, mailbox.id))
      .pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
        next: () => {
          this.mailbox.set({ ...mailbox, categoryGroupIds: checked
            ? [...new Set([...mailbox.categoryGroupIds, groupId])]
            : mailbox.categoryGroupIds.filter((id) => id !== groupId) });
          this.assigning.set(false);
        },
        error: (error: unknown) => {
          input.checked = !checked;
          this.assigning.set(false);
          this.errorMessage.set(getApiErrorMessage(error, 'Unable to update mailbox groups.'));
        },
      });
  }
}
