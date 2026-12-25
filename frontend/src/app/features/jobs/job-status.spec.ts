import { provideHttpClient, withInterceptors } from '@angular/common/http';
import { provideHttpClientTesting, HttpTestingController } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { API_BASE_URL, apiInterceptor } from '../../core/api/api.config';
import { JobStatus } from './job-status';

describe('JobStatus', () => {
  const apiBaseUrl = 'https://localhost:7041/api';
  let http: HttpTestingController;

  beforeEach(() => {
    vi.useFakeTimers();
    TestBed.configureTestingModule({
      providers: [
        provideHttpClient(withInterceptors([apiInterceptor])),
        provideHttpClientTesting(),
        { provide: API_BASE_URL, useValue: apiBaseUrl },
      ],
    });
    http = TestBed.inject(HttpTestingController);
  });

  afterEach(() => {
    http.verify();
    vi.useRealTimers();
  });

  it('polls queued jobs until completion and displays progress without blocking the page', async () => {
    const fixture = TestBed.createComponent(JobStatus);
    fixture.componentRef.setInput('jobId', 'job-1');
    fixture.detectChanges();
    await vi.advanceTimersByTimeAsync(0);

    http.expectOne(`${apiBaseUrl}/sync-jobs/job-1`).flush({
      id: 'job-1',
      mailboxId: 'mailbox-1',
      type: 1,
      status: 0,
      completedItems: 0,
      totalItems: 10,
      createdAt: '2026-12-23T00:00:00Z',
      startedAt: null,
      completedAt: null,
      errorSummary: null,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Queued');

    await vi.advanceTimersByTimeAsync(1000);
    http.expectOne(`${apiBaseUrl}/sync-jobs/job-1`).flush({
      id: 'job-1',
      mailboxId: 'mailbox-1',
      type: 1,
      status: 1,
      completedItems: 4,
      totalItems: 10,
      createdAt: '2026-12-23T00:00:00Z',
      startedAt: '2026-12-23T00:00:01Z',
      completedAt: null,
      errorSummary: null,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('4 of 10');

    await vi.advanceTimersByTimeAsync(1000);
    http.expectOne(`${apiBaseUrl}/sync-jobs/job-1`).flush({
      id: 'job-1',
      mailboxId: 'mailbox-1',
      type: 1,
      status: 2,
      completedItems: 10,
      totalItems: 10,
      createdAt: '2026-12-23T00:00:00Z',
      startedAt: '2026-12-23T00:00:01Z',
      completedAt: '2026-12-23T00:00:10Z',
      errorSummary: null,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Succeeded');

    await vi.advanceTimersByTimeAsync(5000);
    http.expectNone(`${apiBaseUrl}/sync-jobs/job-1`);
  });

  it('shows the server error when a job fails', async () => {
    const fixture = TestBed.createComponent(JobStatus);
    fixture.componentRef.setInput('jobId', 'job-2');
    fixture.detectChanges();
    await vi.advanceTimersByTimeAsync(0);

    http.expectOne(`${apiBaseUrl}/sync-jobs/job-2`).flush({
      id: 'job-2',
      mailboxId: 'mailbox-1',
      type: 2,
      status: 3,
      completedItems: 2,
      totalItems: 5,
      createdAt: '2026-12-23T00:00:00Z',
      startedAt: '2026-12-23T00:00:01Z',
      completedAt: '2026-12-23T00:00:03Z',
      errorSummary: 'Classification service unavailable.',
    });
    fixture.detectChanges();

    expect(fixture.nativeElement.textContent).toContain('Failed');
    expect(fixture.nativeElement.textContent).toContain('Classification service unavailable.');
  });

  it('allows retrying a failed status request without starting a new job', async () => {
    const fixture = TestBed.createComponent(JobStatus);
    fixture.componentRef.setInput('jobId', 'job-3');
    fixture.detectChanges();
    await vi.advanceTimersByTimeAsync(0);
    http.expectOne(`${apiBaseUrl}/sync-jobs/job-3`).flush(null, { status: 500, statusText: 'Error' });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Unable to load job status.');
    (fixture.nativeElement.querySelector('button') as HTMLButtonElement).click();
    fixture.detectChanges();
    await vi.advanceTimersByTimeAsync(0);
    http.expectOne(`${apiBaseUrl}/sync-jobs/job-3`).flush({
      id: 'job-3', mailboxId: 'mailbox-1', type: 1, status: 2, completedItems: 1,
      totalItems: 1, createdAt: '', startedAt: null, completedAt: null, errorSummary: null,
    });
    fixture.detectChanges();
    expect(fixture.nativeElement.textContent).toContain('Succeeded');
  });
});
