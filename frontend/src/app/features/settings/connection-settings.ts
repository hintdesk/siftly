import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { getApiErrorMessage } from '../../core/api/api-error';
import { Mailbox, MailboxApiService } from '../../core/api/mailbox-api.service';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { MailboxJobsService } from '../../core/jobs/mailbox-jobs.service';
import { Icon } from '../../shared/icon';
import { syncFromDateHint, todayIsoDate } from '../../shared/sync-from-date';

@Component({
  selector: 'app-connection-settings',
  imports: [FormsModule, Icon],
  template: `
    <div class="space-y-6">
      @if (errorMessage()) {
        <p role="alert" class="alert-error"><app-icon name="alert" class="mt-0.5" /> {{ errorMessage() }}</p>
      }
      @if (successMessage()) {
        <p role="status" class="alert-success"><app-icon name="check-circle" class="mt-0.5" /> {{ successMessage() }}</p>
      }
      @if (mailbox(); as item) {
        <form id="edit-mailbox-form" class="card" (ngSubmit)="saveMailbox()" #editForm="ngForm">
          <div class="border-b border-slate-100 px-6 py-5">
            <h2 class="font-semibold text-slate-900">IMAP connection</h2>
            <p class="mt-1 text-sm text-slate-500">
              Currently {{ item.username }} at {{ item.host }}:{{ item.port }}. Changes are verified with the password used to unlock this tab.
            </p>
          </div>
          <div class="grid gap-5 px-6 py-6 sm:grid-cols-2">
            <div class="sm:col-span-2">
              <label for="edit-name" class="field-label">Mailbox name</label>
              <input id="edit-name" name="editName" required maxlength="120" [(ngModel)]="editName" class="field-input" />
            </div>
            <div>
              <label for="edit-host" class="field-label">IMAP host</label>
              <input id="edit-host" name="editHost" required maxlength="255" [(ngModel)]="editHost" class="field-input" />
            </div>
            <div>
              <label for="edit-port" class="field-label">Port</label>
              <input id="edit-port" name="editPort" type="number" min="1" max="65535" required [(ngModel)]="editPort" class="field-input" />
            </div>
            <div class="sm:col-span-2">
              <label for="edit-username" class="field-label">Username</label>
              <input id="edit-username" name="editUsername" required maxlength="320" [(ngModel)]="editUsername" class="field-input" />
            </div>
            <div class="sm:col-span-2">
              <label for="edit-sync-from" class="field-label">Sync from</label>
              <input id="edit-sync-from" name="editSyncFromDate" type="date" required [max]="today"
                [(ngModel)]="editSyncFromDate" class="field-input sm:max-w-xs" />
              <p class="field-hint">{{ syncFromDateHint }}</p>
            </div>
          </div>
          <div class="flex justify-end gap-3 rounded-b-2xl border-t border-slate-100 bg-slate-50/60 px-6 py-4">
            <button type="button" class="btn-secondary" [disabled]="saving()" (click)="reset(item)">Reset</button>
            <button type="submit" class="btn-primary" [disabled]="editForm.invalid || saving() || jobs.busy()">
              {{ saving() && !confirmingDelete() ? 'Saving…' : 'Save connection' }}
            </button>
          </div>
        </form>

        <section class="card border-rose-200" aria-labelledby="danger-zone-title">
          <div class="flex flex-wrap items-center justify-between gap-4 px-6 py-5">
            <div>
              <h2 id="danger-zone-title" class="font-semibold text-rose-700">Delete mailbox</h2>
              <p class="mt-1 text-sm text-slate-500">Removes the mailbox with its imported emails and categories.</p>
            </div>
            @if (!confirmingDelete()) {
              <button id="delete-mailbox" type="button" class="btn-danger-outline"
                [disabled]="saving() || jobs.busy()" (click)="confirmingDelete.set(true)">
                <app-icon name="trash" /> Delete mailbox
              </button>
            }
          </div>
          @if (confirmingDelete()) {
            <div aria-label="Confirm mailbox deletion" role="group" class="rounded-b-2xl border-t border-rose-100 bg-rose-50/70 px-6 py-4">
              <p class="text-sm text-rose-900">Permanently delete this mailbox and its imported emails and categories? This cannot be undone.</p>
              <div class="mt-4 flex gap-3">
                <button id="confirm-delete-mailbox" type="button" class="btn-danger" [disabled]="saving()" (click)="deleteMailbox()">Permanently delete</button>
                <button type="button" class="btn-secondary" [disabled]="saving()" (click)="confirmingDelete.set(false)">Cancel</button>
              </div>
            </div>
          }
        </section>
      } @else if (!errorMessage()) {
        <div class="card h-64 animate-pulse bg-slate-100/60" role="status" aria-label="Loading mailbox"></div>
      }
    </div>
  `,
})
export class ConnectionSettings implements OnInit {
  private readonly api = inject(MailboxApiService);
  private readonly destroyRef = inject(DestroyRef);
  private readonly router = inject(Router);
  readonly session = inject(MailboxSessionService);
  readonly jobs = inject(MailboxJobsService);
  readonly mailbox = signal<Mailbox | null>(null);
  readonly errorMessage = signal('');
  readonly successMessage = signal('');
  readonly saving = signal(false);
  readonly confirmingDelete = signal(false);
  editName = '';
  editHost = '';
  editPort = 993;
  editUsername = '';
  editSyncFromDate = '';
  protected readonly today = todayIsoDate();
  protected readonly syncFromDateHint = syncFromDateHint;

  ngOnInit(): void {
    const id = this.session.mailboxId();
    if (!id) return;
    this.api.getMailbox(id).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (mailbox) => { this.mailbox.set(mailbox); this.reset(mailbox); },
      error: (error: unknown) => this.errorMessage.set(getApiErrorMessage(error, 'Unable to load mailbox.')),
    });
  }

  reset(mailbox: Mailbox): void {
    this.editName = mailbox.name;
    this.editHost = mailbox.host;
    this.editPort = mailbox.port;
    this.editUsername = mailbox.username;
    this.editSyncFromDate = mailbox.syncFromDate;
  }

  saveMailbox(): void {
    const mailbox = this.mailbox();
    const credentials = mailbox && this.session.credentialsFor(mailbox.id);
    if (!mailbox || !credentials || this.saving() || this.jobs.busy() ||
        !this.editName.trim() || !this.editHost.trim() || !this.editUsername.trim() || !this.editSyncFromDate ||
        !Number.isInteger(this.editPort) || this.editPort < 1 || this.editPort > 65535) return;
    const version = this.session.version;
    const request = { name: this.editName.trim(), host: this.editHost.trim(), port: this.editPort,
      username: this.editUsername.trim(), password: credentials.password, categoryGroupIds: [...mailbox.categoryGroupIds],
      syncFromDate: this.editSyncFromDate };
    this.saving.set(true);
    this.errorMessage.set('');
    this.successMessage.set('');
    this.api.updateMailbox(mailbox.id, request).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.saving.set(false);
        if (this.session.version !== version) return;
        this.mailbox.set({ ...mailbox, name: request.name, host: request.host, port: request.port, username: request.username,
          syncFromDate: request.syncFromDate });
        this.session.mailboxName.set(request.name);
        this.successMessage.set('Connection saved.');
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
        this.saving() || this.jobs.busy()) return;
    const version = this.session.version;
    this.saving.set(true);
    this.errorMessage.set('');
    this.successMessage.set('');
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
}
