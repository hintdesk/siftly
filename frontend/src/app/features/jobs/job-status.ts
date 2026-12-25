import { Component, effect, inject, input, output, signal } from '@angular/core';
import { JobsApiService, SyncJob, SyncJobStatus, SyncJobType } from '../../core/api/jobs-api.service';
import { getApiErrorMessage } from '../../core/api/api-error';
import { Icon } from '../../shared/icon';

@Component({
  selector: 'app-job-status',
  imports: [Icon],
  template: `
    <div aria-live="polite">
      @if (errorMessage()) {
        <div class="flex items-start gap-3">
          <app-icon name="alert" [size]="18" class="mt-0.5 text-rose-500" />
          <div class="min-w-0 flex-1">
            <p class="text-sm text-rose-700" role="alert">{{ errorMessage() }}</p>
            <button type="button" class="mt-1 text-sm font-medium text-indigo-600 hover:text-indigo-500" (click)="retry()">Retry status</button>
          </div>
        </div>
      } @else if (job(); as currentJob) {
        <div class="flex items-start gap-3">
          @switch (currentJob.status) {
            @case (statuses.Succeeded) { <app-icon name="check-circle" [size]="18" class="mt-0.5 text-emerald-500" /> }
            @case (statuses.Failed) { <app-icon name="alert" [size]="18" class="mt-0.5 text-rose-500" /> }
            @default { <app-icon name="sync" [size]="18" class="mt-0.5 animate-spin text-indigo-500" /> }
          }
          <div class="min-w-0 flex-1">
            <div class="flex items-baseline justify-between gap-3">
              <p class="text-sm font-semibold text-slate-900">
                {{ typeName(currentJob.type) }} · {{ statusName(currentJob.status) }}
              </p>
              @if (currentJob.totalItems !== null) {
                <p class="shrink-0 text-xs tabular-nums text-slate-500">
                  {{ currentJob.completedItems }} of {{ currentJob.totalItems }} emails
                </p>
              }
            </div>
            @if (currentJob.status === statuses.Running && currentJob.totalItems && currentJob.totalItems > 0) {
              <div
                class="mt-2.5 h-1.5 overflow-hidden rounded-full bg-slate-100"
                role="progressbar"
                aria-label="Job progress"
                [attr.aria-valuenow]="progressPercent(currentJob)"
                aria-valuemin="0"
                aria-valuemax="100"
              >
                <div class="h-full rounded-full bg-indigo-500 transition-all" [style.width.%]="progressPercent(currentJob)"></div>
              </div>
            }
            @if (currentJob.errorSummary) {
              <p class="mt-1.5 text-sm text-rose-700" role="alert">{{ currentJob.errorSummary }}</p>
            }
          </div>
        </div>
      } @else {
        <div class="flex items-center gap-3">
          <app-icon name="sync" [size]="18" class="animate-spin text-indigo-500" />
          <p class="text-sm text-slate-600" role="status">Loading job status…</p>
        </div>
      }
    </div>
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
