import { Injectable, computed, inject, signal } from '@angular/core';
import { SyncJob, SyncJobStatus } from '../api/jobs-api.service';
import { MailboxApiService } from '../api/mailbox-api.service';
import { MailboxSessionService } from '../auth/mailbox-session.service';

export type MailboxJobKind = 'sync' | 'resync-all';

@Injectable({ providedIn: 'root' })
export class MailboxJobsService {
  private readonly api = inject(MailboxApiService);
  private readonly session = inject(MailboxSessionService);
  private readonly starting = signal(false);
  private readonly lastJob = signal<SyncJob | null>(null);
  private readonly countedJobIds = new Set<string>();

  readonly error = signal('');
  /** Increments whenever a tracked job succeeds so views can reload their data. */
  readonly completedRuns = signal(0);
  readonly job = computed(() => {
    const job = this.lastJob();
    return job && job.id === this.session.jobId() ? job : null;
  });
  readonly busy = computed(() => {
    if (this.starting()) return true;
    if (!this.session.jobId()) return false;
    const job = this.job();
    return !job || job.status === SyncJobStatus.Queued || job.status === SyncJobStatus.Running;
  });

  start(kind: MailboxJobKind): void {
    const id = this.session.mailboxId();
    const credentials = id && this.session.credentialsFor(id);
    if (!id || !credentials || this.busy()) return;
    const version = this.session.version;
    this.starting.set(true);
    this.error.set('');
    const request = kind === 'resync-all'
      ? this.api.resyncAll(id, credentials.password)
      : this.api.sync(id, credentials.password);
    request.subscribe({
      next: ({ jobId }) => {
        this.starting.set(false);
        if (this.session.version === version) this.session.jobId.set(jobId);
      },
      error: () => {
        this.starting.set(false);
        if (this.session.version === version) this.error.set('Unable to start the mailbox job.');
      },
    });
  }

  report(job: SyncJob): void {
    if (job.id !== this.session.jobId()) return;
    this.lastJob.set(job);
    if (job.status === SyncJobStatus.Succeeded && !this.countedJobIds.has(job.id)) {
      this.countedJobIds.add(job.id);
      this.completedRuns.update((count) => count + 1);
    }
  }

  dismiss(): void {
    this.error.set('');
    if (!this.busy()) this.session.jobId.set(null);
  }
}
