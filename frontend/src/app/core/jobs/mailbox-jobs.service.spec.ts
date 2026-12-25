import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { apiInterceptor } from '../api/api.config';
import { SyncJob, SyncJobStatus } from '../api/jobs-api.service';
import { MailboxSessionService } from '../auth/mailbox-session.service';
import { MailboxJobsService } from './mailbox-jobs.service';

describe('MailboxJobsService', () => {
  let http: HttpTestingController;
  let session: MailboxSessionService;
  let jobs: MailboxJobsService;
  const job = (id: string, status: SyncJobStatus): SyncJob => ({ id, mailboxId: 'm1', type: 1, status,
    completedItems: 0, totalItems: 1, createdAt: '', startedAt: null, completedAt: null, errorSummary: null });

  beforeEach(() => {
    TestBed.configureTestingModule({ providers: [
      provideHttpClient(withInterceptors([apiInterceptor])), provideHttpClientTesting(),
    ] });
    http = TestBed.inject(HttpTestingController);
    session = TestBed.inject(MailboxSessionService);
    jobs = TestBed.inject(MailboxJobsService);
    session.establish('m1', 'secret', 'token');
  });
  afterEach(() => http.verify());

  it('sends the in-memory password and bearer token and tracks the started sync job', () => {
    jobs.start('sync');
    expect(jobs.busy()).toBe(true);
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const request = http.expectOne('/api/mailboxes/m1/sync');
    expect(request.request.body).toEqual({ password: 'secret' });
    expect(request.request.headers.get('Authorization')).toBe('Bearer token');
    request.flush({ jobId: 'job1' });
    expect(session.jobId()).toBe('job1');
    expect(jobs.busy()).toBe(true);
  });

  it('does not start another job while one is running and becomes idle once it finishes', () => {
    jobs.start('resync-all');
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    const resync = http.expectOne('/api/mailboxes/m1/resync-all');
    expect(resync.request.body).toEqual({ password: 'secret' });
    resync.flush({ jobId: 'job2' });
    jobs.report(job('job2', SyncJobStatus.Running));
    jobs.start('sync');
    http.expectNone('/api/mailboxes/m1/sync');

    jobs.report(job('job2', SyncJobStatus.Succeeded));
    jobs.report(job('job2', SyncJobStatus.Succeeded));
    expect(jobs.busy()).toBe(false);
    expect(jobs.completedRuns()).toBe(1);
    jobs.dismiss();
    expect(session.jobId()).toBeNull();
  });

  it('reports a failure to start without tracking a job', () => {
    jobs.start('sync');
    http.expectOne('/api/antiforgery').flush({ requestToken: 'csrf' });
    http.expectOne('/api/mailboxes/m1/sync').flush(null, { status: 409, statusText: 'Conflict' });
    expect(jobs.error()).toBe('Unable to start the mailbox job.');
    expect(jobs.busy()).toBe(false);
    expect(session.jobId()).toBeNull();
  });
});
