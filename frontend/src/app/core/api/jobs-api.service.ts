import { HttpClient } from '@angular/common/http';
import { Injectable, inject } from '@angular/core';
import { Observable, exhaustMap, takeWhile, timer } from 'rxjs';
import { API_BASE_URL } from './api.config';

export enum SyncJobType {
  InitialImport = 0,
  Sync = 1,
  ResyncAll = 2,
}

export enum SyncJobStatus {
  Queued = 0,
  Running = 1,
  Succeeded = 2,
  Failed = 3,
}

export interface SyncJob {
  id: string;
  mailboxId: string;
  type: SyncJobType;
  status: SyncJobStatus;
  completedItems: number;
  totalItems: number | null;
  createdAt: string;
  startedAt: string | null;
  completedAt: string | null;
  errorSummary: string | null;
}

@Injectable({ providedIn: 'root' })
export class JobsApiService {
  private readonly http = inject(HttpClient);
  private readonly apiBaseUrl = inject(API_BASE_URL);

  watch(jobId: string): Observable<SyncJob> {
    return timer(0, 1000).pipe(
      exhaustMap(() => this.http.get<SyncJob>(`${this.apiBaseUrl}/sync-jobs/${jobId}`)),
      takeWhile(
        (job) =>
          job.status === SyncJobStatus.Queued || job.status === SyncJobStatus.Running,
        true,
      ),
    );
  }
}
