using System.Data;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Services;

public sealed class SqlJobQueue(ApplicationDbContext database, TransientJobCredentials credentials) : IJobQueue
{
    public async Task<Guid> EnqueueAsync(
        Guid mailboxId,
        string password,
        SyncJobType type,
        CancellationToken cancellationToken)
    {
        var currentTransaction = database.Database.CurrentTransaction;
        if (currentTransaction is not null)
        {
            return (await EnqueueWithinTransactionAsync(
                mailboxId,
                password,
                type,
                cancellationToken)).JobId;
        }

        for (var attempt = 0; ; attempt++)
        {
            (Guid JobId, bool Created) result = default;
            try
            {
                await using var transaction = await database.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable, cancellationToken);
                result = await EnqueueWithinTransactionAsync(mailboxId, password, type, cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                return result.JobId;
            }
            catch (Exception exception) when (attempt < 4 && PostgresConcurrency.IsSerializationFailure(exception))
            {
                if (result.Created)
                {
                    credentials.Remove(result.JobId);
                }
                database.ChangeTracker.Clear();
                await Task.Delay(TimeSpan.FromMilliseconds(20 * (attempt + 1)), cancellationToken);
            }
            catch
            {
                if (result.Created)
                {
                    credentials.Remove(result.JobId);
                }
                throw;
            }
        }
    }

    private async Task<(Guid JobId, bool Created)> EnqueueWithinTransactionAsync(
        Guid mailboxId,
        string password,
        SyncJobType type,
        CancellationToken cancellationToken)
    {
        var mailboxExists = await database.Mailboxes.AnyAsync(
            mailbox => mailbox.Id == mailboxId,
            cancellationToken);
        if (!mailboxExists)
        {
            throw new InvalidOperationException("The mailbox does not exist.");
        }

        var existingJob = await database.SyncJobs
            .Where(job =>
                job.MailboxId == mailboxId &&
                (job.Status == SyncJobStatus.Queued || job.Status == SyncJobStatus.Running))
            .FirstOrDefaultAsync(cancellationToken);
        if (existingJob is not null)
        {
            if (existingJob.Type == type)
            {
                return (existingJob.Id, false);
            }

            throw new ActiveMailboxJobException(existingJob.Id, existingJob.Type);
        }

        var job = new SyncJob
        {
            MailboxId = mailboxId,
            WorkerId = credentials.WorkerId,
            Type = type,
            Status = SyncJobStatus.Queued,
            LeaseExpiresAt = DateTimeOffset.UtcNow.AddMinutes(5),
        };
        credentials.Add(job.Id, password);
        try
        {
            database.SyncJobs.Add(job);
            await database.SaveChangesAsync(cancellationToken);
        }
        catch
        {
            credentials.Remove(job.Id);
            throw;
        }
        return (job.Id, true);
    }

    public async Task<SyncJob?> ClaimNextAsync(
        TimeSpan leaseDuration,
        CancellationToken cancellationToken)
    {
        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration));
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var job = await database.SyncJobs
            .Where(candidate =>
                candidate.Status == SyncJobStatus.Queued &&
                candidate.WorkerId == credentials.WorkerId &&
                !database.SyncJobs.Any(active =>
                    active.MailboxId == candidate.MailboxId &&
                    active.Status == SyncJobStatus.Running))
            .OrderBy(candidate => candidate.Id)
            .FirstOrDefaultAsync(cancellationToken);

        if (job is null)
        {
            await transaction.CommitAsync(cancellationToken);
            return null;
        }

        var now = DateTimeOffset.UtcNow;
        job.Status = SyncJobStatus.Running;
        job.StartedAt = now;
        job.LeaseExpiresAt = now.Add(leaseDuration);
        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return job;
    }

    public async Task<int> FailExpiredRunningJobsAsync(CancellationToken cancellationToken)
    {
        var now = DateTimeOffset.UtcNow;
        var runningJobs = await database.SyncJobs
            .AsNoTracking()
            .Where(job => job.Status == SyncJobStatus.Running || job.Status == SyncJobStatus.Queued)
            .ToListAsync(cancellationToken);
        var expiredJobs = runningJobs
            .Where(job => job.LeaseExpiresAt is not null && job.LeaseExpiresAt <= now)
            .ToArray();

        var failedCount = 0;
        foreach (var job in expiredJobs)
        {
            failedCount += await database.SyncJobs
                .Where(candidate => candidate.Id == job.Id &&
                    (candidate.Status == SyncJobStatus.Running || candidate.Status == SyncJobStatus.Queued) &&
                    candidate.LeaseExpiresAt == job.LeaseExpiresAt)
                .ExecuteUpdateAsync(updates => updates
                    .SetProperty(candidate => candidate.Status, SyncJobStatus.Failed)
                    .SetProperty(candidate => candidate.LeaseExpiresAt, (DateTimeOffset?)null)
                    .SetProperty(candidate => candidate.CompletedAt, now)
                    .SetProperty(candidate => candidate.ErrorSummary, "The worker stopped before the job completed. Run it again."),
                    cancellationToken);
        }

        return failedCount;
    }

    public async Task RenewQueuedLeasesAsync(CancellationToken cancellationToken)
    {
        var jobIds = credentials.JobIds();
        if (jobIds.Length == 0)
        {
            return;
        }
        await database.SyncJobs
            .Where(job => job.Status == SyncJobStatus.Queued &&
                job.WorkerId == credentials.WorkerId && jobIds.Contains(job.Id))
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(job => job.LeaseExpiresAt, DateTimeOffset.UtcNow.AddMinutes(5)),
                cancellationToken);
        var activeIds = await database.SyncJobs.AsNoTracking()
            .Where(job => (job.Status == SyncJobStatus.Queued || job.Status == SyncJobStatus.Running) &&
                job.WorkerId == credentials.WorkerId && jobIds.Contains(job.Id))
            .Select(job => job.Id).ToArrayAsync(cancellationToken);
        credentials.Prune(activeIds.ToHashSet());
    }

    public async Task RenewLeaseAsync(
        Guid jobId,
        TimeSpan leaseDuration,
        CancellationToken cancellationToken)
    {
        if (leaseDuration <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(nameof(leaseDuration));
        }

        var updatedCount = await database.SyncJobs
            .Where(job => job.Id == jobId && job.Status == SyncJobStatus.Running)
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(job => job.LeaseExpiresAt, DateTimeOffset.UtcNow.Add(leaseDuration)),
                cancellationToken);
        if (updatedCount != 1)
        {
            throw new InvalidOperationException("The job lease can only be renewed while the job is running.");
        }
    }

    public async Task UpdateProgressAsync(
        Guid jobId,
        int completedItems,
        int? totalItems,
        CancellationToken cancellationToken)
    {
        if (completedItems < 0 || totalItems < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(completedItems));
        }

        var updatedCount = await database.SyncJobs
            .Where(job => job.Id == jobId && job.Status == SyncJobStatus.Running)
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(job => job.CompletedItems, completedItems)
                .SetProperty(job => job.TotalItems, totalItems)
                .SetProperty(job => job.LeaseExpiresAt, DateTimeOffset.UtcNow.AddMinutes(2)),
                cancellationToken);
        if (updatedCount != 1)
        {
            throw new InvalidOperationException("Progress can only be updated for a running job.");
        }
    }

    public async Task CompleteAsync(
        Guid jobId,
        SyncJobStatus status,
        string? errorSummary,
        CancellationToken cancellationToken)
    {
        if (status is not (SyncJobStatus.Succeeded or SyncJobStatus.Failed))
        {
            throw new ArgumentOutOfRangeException(nameof(status), "A job must complete as Succeeded or Failed.");
        }

        var safeSummary = errorSummary is null ? null : errorSummary[..Math.Min(errorSummary.Length, 1000)];
        var updatedCount = await database.SyncJobs
            .Where(job => job.Id == jobId && job.Status == SyncJobStatus.Running)
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(job => job.Status, status)
                .SetProperty(job => job.CompletedAt, DateTimeOffset.UtcNow)
                .SetProperty(job => job.LeaseExpiresAt, (DateTimeOffset?)null)
                .SetProperty(job => job.ErrorSummary, safeSummary),
                cancellationToken);
        if (updatedCount != 1)
        {
            throw new InvalidOperationException("Only a running job can be completed.");
        }
    }
}
