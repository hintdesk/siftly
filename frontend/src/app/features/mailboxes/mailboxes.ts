import { Component, DestroyRef, OnInit, inject, signal } from '@angular/core';
import { takeUntilDestroyed } from '@angular/core/rxjs-interop';
import { FormsModule } from '@angular/forms';
import { Router } from '@angular/router';
import { MailboxApiService, PublicMailbox } from '../../core/api/mailbox-api.service';
import { MailboxSessionService } from '../../core/auth/mailbox-session.service';
import { Autofocus } from '../../shared/autofocus';
import { Icon } from '../../shared/icon';
import { avatarGradient, initialOf } from '../../shared/palette';
import { defaultSyncFromDate, syncFromDateHint, todayIsoDate } from '../../shared/sync-from-date';

@Component({
  imports: [FormsModule, Icon, Autofocus],
  selector: 'app-mailboxes',
  host: { '(document:keydown.escape)': 'closeDialogs()' },
  template: `
    <div class="relative isolate overflow-hidden">
      <div class="pointer-events-none absolute inset-x-0 -top-40 -z-10 h-[28rem] bg-[radial-gradient(ellipse_at_top,var(--color-indigo-100),transparent_65%)]"></div>
      <section class="mx-auto max-w-5xl px-4 pb-20 pt-14 sm:px-6 lg:px-8">
        <div class="mx-auto max-w-2xl text-center">
          <span class="inline-flex items-center gap-1.5 rounded-full border border-indigo-100 bg-white/70 px-3 py-1 text-xs font-medium text-indigo-700 shadow-xs">
            <app-icon name="lock" [size]="12" /> Passwords stay in this browser tab
          </span>
          <h1 class="mt-5 text-4xl font-semibold tracking-tight text-slate-900 sm:text-5xl">Your mailboxes</h1>
          <p class="mt-4 text-base text-slate-600">Pick a mailbox and unlock it with its IMAP password, or connect a new one.</p>
        </div>

        <div class="mx-auto mt-8 max-w-3xl space-y-3">
          @if (session.expired()) {
            <p role="alert" class="alert-error"><app-icon name="alert" class="mt-0.5" /> Your mailbox session expired. Unlock it again.</p>
          }
          @if (errorMessage() && !selectedMailboxId && !creating()) {
            <p role="alert" class="alert-error"><app-icon name="alert" class="mt-0.5" /> {{ errorMessage() }}</p>
          }
        </div>

        <div class="mt-10 grid gap-4 sm:grid-cols-2 lg:grid-cols-3">
          @if (loading()) {
            @for (placeholder of [1, 2, 3]; track placeholder) {
              <div class="card h-[88px] animate-pulse bg-slate-100/60" role="presentation"></div>
            }
            <p role="status" class="sr-only">Loading mailboxes…</p>
          } @else {
            @for (mailbox of mailboxes(); track mailbox.id) {
              <button type="button" [disabled]="busy()" (click)="selectMailbox(mailbox.id)"
                class="card group flex items-center gap-4 p-5 text-left transition hover:-translate-y-0.5 hover:border-indigo-200 hover:shadow-md focus-visible:outline-2 focus-visible:outline-indigo-500 disabled:opacity-60">
                <span class="flex size-11 shrink-0 items-center justify-center rounded-xl bg-gradient-to-br text-base font-semibold text-white shadow-sm"
                  [class]="avatarGradient(mailbox.id)">{{ initialOf(mailbox.name) }}</span>
                <span class="min-w-0 flex-1">
                  <span class="block truncate font-semibold text-slate-900">{{ mailbox.name }}</span>
                  <span class="mt-0.5 block text-sm text-slate-500">Locked</span>
                </span>
                <app-icon name="lock" class="text-slate-300 transition group-hover:text-indigo-500" />
              </button>
            }
            <button id="open-connect-mailbox" type="button" [disabled]="busy()" (click)="openCreate()"
              class="flex min-h-[88px] items-center justify-center gap-2 rounded-2xl border-2 border-dashed border-slate-200 p-5 text-sm font-medium text-slate-500 transition hover:border-indigo-300 hover:bg-white hover:text-indigo-600 focus-visible:outline-2 focus-visible:outline-indigo-500">
              <app-icon name="plus" [size]="18" /> Connect mailbox
            </button>
          }
        </div>
        @if (!loading() && !mailboxes().length) {
          <p class="mt-6 text-center text-sm text-slate-500">No mailboxes connected yet.</p>
        }
      </section>
    </div>

    @if (selectedMailboxId) {
      <div class="fixed inset-0 z-50 flex items-center justify-center bg-slate-900/40 p-4 backdrop-blur-sm" (click)="closeDialogs()">
        <div role="dialog" aria-modal="true" aria-labelledby="unlock-title" class="card w-full max-w-sm p-6 shadow-2xl"
          (click)="$event.stopPropagation()">
          <div class="flex flex-col items-center text-center">
            <span class="flex size-12 items-center justify-center rounded-2xl bg-gradient-to-br text-lg font-semibold text-white shadow-sm"
              [class]="avatarGradient(selectedMailboxId)">{{ initialOf(selectedName()) }}</span>
            <h2 id="unlock-title" class="mt-4 text-lg font-semibold text-slate-900">Unlock {{ selectedName() }}</h2>
            <p class="mt-1 text-sm text-slate-500">Enter the IMAP password for this mailbox.</p>
          </div>
          <form class="mt-6 space-y-4" (ngSubmit)="unlock()" #unlockForm="ngForm">
            <div>
              <label for="unlock-password" class="field-label">IMAP password</label>
              <input id="unlock-password" name="unlockPassword" type="password" autocomplete="off" required appAutofocus
                class="field-input" [(ngModel)]="unlockPassword" />
            </div>
            @if (errorMessage()) {
              <p role="alert" class="alert-error"><app-icon name="alert" class="mt-0.5" /> {{ errorMessage() }}</p>
            }
            <div class="flex gap-3">
              <button type="button" class="btn-secondary flex-1" [disabled]="busy()" (click)="closeDialogs()">Cancel</button>
              <button type="submit" class="btn-primary flex-1" [disabled]="unlockForm.invalid || busy()">
                {{ busy() ? 'Unlocking…' : 'Unlock mailbox' }}
              </button>
            </div>
          </form>
        </div>
      </div>
    }

    @if (creating()) {
      <div class="fixed inset-0 z-50 flex items-center justify-center overflow-y-auto bg-slate-900/40 p-4 backdrop-blur-sm" (click)="closeDialogs()">
        <div role="dialog" aria-modal="true" aria-labelledby="connect-title" class="card w-full max-w-lg p-6 shadow-2xl"
          (click)="$event.stopPropagation()">
          <div class="flex items-start justify-between gap-4">
            <div>
              <h2 id="connect-title" class="text-lg font-semibold text-slate-900">Connect mailbox</h2>
              <p class="mt-1 text-sm text-slate-500">We verify the IMAP login, then import and classify your emails.</p>
            </div>
            <button type="button" class="btn-icon -mr-2 -mt-1" aria-label="Close" [disabled]="busy()" (click)="closeDialogs()">
              <app-icon name="x" />
            </button>
          </div>
          <form class="mt-6 space-y-4" (ngSubmit)="createMailbox()" #createForm="ngForm">
            <div>
              <label class="field-label" for="connect-name">Mailbox name</label>
              <input id="connect-name" name="name" required maxlength="120" placeholder="e.g. Family" appAutofocus
                [(ngModel)]="name" class="field-input" />
            </div>
            <div class="grid grid-cols-[1fr_7rem] gap-3">
              <div>
                <label class="field-label" for="connect-host">IMAP host</label>
                <input id="connect-host" name="host" required maxlength="255" placeholder="imap.example.com"
                  [(ngModel)]="host" class="field-input" />
              </div>
              <div>
                <label class="field-label" for="connect-port">Port</label>
                <input id="connect-port" name="port" type="number" min="1" max="65535" required [(ngModel)]="port" class="field-input" />
              </div>
            </div>
            <div>
              <label class="field-label" for="connect-username">Username</label>
              <input id="connect-username" name="username" required maxlength="320" autocomplete="off"
                [(ngModel)]="username" class="field-input" />
            </div>
            <div>
              <label class="field-label" for="connect-password">IMAP password</label>
              <input id="connect-password" name="password" type="password" autocomplete="off" required maxlength="1024"
                [(ngModel)]="password" class="field-input" />
              <p class="field-hint">Never stored on the server. It is lost when this tab closes or refreshes.</p>
            </div>
            <div>
              <label class="field-label" for="connect-sync-from">Sync from</label>
              <input id="connect-sync-from" name="syncFromDate" type="date" required [max]="today"
                [(ngModel)]="syncFromDate" class="field-input" />
              <p class="field-hint">{{ syncFromDateHint }}</p>
            </div>
            @if (errorMessage()) {
              <p role="alert" class="alert-error"><app-icon name="alert" class="mt-0.5" /> {{ errorMessage() }}</p>
            }
            <div class="flex justify-end gap-3 pt-2">
              <button type="button" class="btn-secondary" [disabled]="busy()" (click)="closeDialogs()">Cancel</button>
              <button type="submit" class="btn-primary" [disabled]="createForm.invalid || busy()">
                {{ busy() ? 'Connecting…' : 'Connect and import' }}
              </button>
            </div>
          </form>
        </div>
      </div>
    }
  `,
})
export class Mailboxes implements OnInit {
  private readonly api = inject(MailboxApiService);
  readonly session = inject(MailboxSessionService);
  private readonly router = inject(Router);
  private readonly destroyRef = inject(DestroyRef);
  protected readonly avatarGradient = avatarGradient;
  protected readonly initialOf = initialOf;
  readonly mailboxes = signal<PublicMailbox[]>([]);
  readonly loading = signal(true);
  readonly busy = signal(false);
  readonly creating = signal(false);
  readonly errorMessage = signal('');
  selectedMailboxId = '';
  unlockPassword = '';
  name = '';
  host = '';
  port = 993;
  username = '';
  password = '';
  syncFromDate = defaultSyncFromDate();
  protected readonly today = todayIsoDate();
  protected readonly syncFromDateHint = syncFromDateHint;
  ngOnInit(): void {
    this.api.listMailboxes().pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (mailboxes) => { this.mailboxes.set(mailboxes); this.loading.set(false); },
      error: () => { this.loading.set(false); this.errorMessage.set('Unable to load mailboxes.'); },
    });
  }

  selectedName(): string {
    return this.mailboxes().find((mailbox) => mailbox.id === this.selectedMailboxId)?.name ?? 'mailbox';
  }

  selectMailbox(id: string): void {
    if (this.busy()) return;
    this.session.lock();
    this.creating.set(false);
    this.selectedMailboxId = id;
    this.unlockPassword = '';
    this.errorMessage.set('');
  }

  openCreate(): void {
    if (this.busy()) return;
    this.selectedMailboxId = '';
    this.unlockPassword = '';
    this.errorMessage.set('');
    this.creating.set(true);
  }

  closeDialogs(): void {
    if (this.busy()) return;
    this.selectedMailboxId = '';
    this.unlockPassword = '';
    this.password = '';
    this.creating.set(false);
    this.errorMessage.set('');
  }

  unlock(): void {
    if (this.busy() || !this.selectedMailboxId || !this.unlockPassword) return;
    const password = this.unlockPassword;
    const name = this.selectedName();
    this.unlockPassword = '';
    this.errorMessage.set('');
    this.busy.set(true);
    this.session.unlock(this.selectedMailboxId, password).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: () => {
        this.busy.set(false);
        this.session.mailboxName.set(name);
        void this.router.navigateByUrl('/dashboard');
      },
      error: () => { this.busy.set(false); this.errorMessage.set('Unable to unlock the mailbox. Check the password and try again.'); },
    });
  }

  createMailbox(): void {
    if (this.busy() || !this.name.trim() || !this.host.trim() || !this.username.trim() || !this.password ||
        !this.syncFromDate || !Number.isInteger(this.port) || this.port < 1 || this.port > 65535) return;
    const request = { name: this.name.trim(), host: this.host.trim(), port: this.port,
      username: this.username.trim(), password: this.password, categoryGroupIds: [], syncFromDate: this.syncFromDate };
    const generation = this.session.lock();
    this.password = '';
    this.errorMessage.set('');
    this.busy.set(true);
    this.api.createMailbox(request).pipe(takeUntilDestroyed(this.destroyRef)).subscribe({
      next: (created) => {
        this.busy.set(false);
        try {
          this.session.establish(created.mailbox.id, request.password, created.token, generation);
          this.session.mailboxName.set(created.mailbox.name ?? request.name);
          this.session.jobId.set(created.initialJobId);
          this.creating.set(false);
          void this.router.navigateByUrl('/dashboard');
        } catch {
          this.errorMessage.set('Mailbox created, but the API did not return a session. Unlock it to continue.');
        }
      },
      error: () => { this.busy.set(false); this.errorMessage.set('Unable to connect the mailbox. Check its settings and try again.'); },
    });
  }
}
