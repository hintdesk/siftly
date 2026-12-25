import { Component, effect, inject, input, output, signal } from '@angular/core';
import { JobsApiService, SyncJob, SyncJobStatus, SyncJobType } from '../../core/api/jobs-api.service';
import { getApiErrorMessage } from '../../core/api/api-error';

@Component({
  selector: 'app-job-status',
  template: `
    <aside class="mt-4 rounded-xl border border-slate-200 bg-slate-50 p-4" aria-live="polite">
      @if (errorMessage()) {
        <p class="text-sm text-rose-700" role="alert">{{ errorMessage() }}</p>
        <button type="button" class="mt-2 text-sm text-teal-700 underline" (click)="retry()">Retry status</button>
      } @else if (job(); as currentJob) {
        <div class="flex flex-wrap items-center justify-between gap-2">
          <p class="text-sm font-semibold text-slate-900">
            {{ typeName(currentJob.type) }} · {{ statusName(currentJob.status) }}
          </p>
          @if (currentJob.totalItems !== null) {
            <p class="text-xs text-slate-600">
              {{ currentJob.completedItems }} of {{ currentJob.totalItems }} emails
            </p>
          }
        </div>
        @if (currentJob.status === statuses.Running && currentJob.totalItems && currentJob.totalItems > 0) {
          <div
            class="mt-3 h-2 overflow-hidden rounded-full bg-slate-200"
            role="progressbar"
            aria-label="Job progress"
            [attr.aria-valuenow]="progressPercent(currentJob)"
            aria-valuemin="0"
            aria-valuemax="100"
          >
            <div class="h-full rounded-full bg-teal-600 transition-all" [style.width.%]="progressPercent(currentJob)"></div>
          </div>
        }
        @if (currentJob.errorSummary) {
          <p class="mt-2 text-sm text-rose-700" role="alert">{{ currentJob.errorSummary }}</p>
        }
      } @else {
        <p class="text-sm text-slate-600" role="status">Loading job status…</p>
      }
    </aside>
  `,
})
export class JobStatus {
  readonly jobId = input<string | null>(null);
  readonly statusChange = output<SyncJob>();
  readonly job = signal<SyncJob | null>(null);
  readonly errorMessage = signal('');
  readonly statuses = SyncJobStatus;

  private readonly jobsApi = inject(JobsApiService);
  private readonly retryCount = signal(0);

  constructor() {
    effect((onCleanup) => {
      const jobId = this.jobId();
      this.retryCount();
      this.job.set(null);
      this.errorMessage.set('');
      if (!jobId) {
        return;
      }

      const subscription = this.jobsApi.watch(jobId).subscribe({
        next: (job) => {
          this.job.set(job);
          this.statusChange.emit(job);
        },
        error: (error: unknown) => {
          this.errorMessage.set(getApiErrorMessage(error, 'Unable to load job status.'));
        },
      });
      onCleanup(() => subscription.unsubscribe());
    });
  }

  retry(): void {
    this.retryCount.update((count) => count + 1);
  }

  statusName(status: SyncJobStatus): string {
    return {
      [SyncJobStatus.Queued]: 'Queued',
      [SyncJobStatus.Running]: 'Running',
      [SyncJobStatus.Succeeded]: 'Succeeded',
      [SyncJobStatus.Failed]: 'Failed',
    }[status] ?? 'Unknown';
  }

  typeName(type: SyncJobType): string {
    return {
      [SyncJobType.InitialImport]: 'Initial import',
      [SyncJobType.Sync]: 'Sync',
      [SyncJobType.ResyncAll]: 'Resync all',
    }[type] ?? 'Mailbox job';
  }

  progressPercent(job: SyncJob): number {
    if (!job.totalItems || job.totalItems <= 0) {
      return 0;
    }

    return Math.min(100, Math.round((job.completedItems / job.totalItems) * 100));
  }
}
