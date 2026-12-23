using System.Data;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Services;

public sealed class SqlJobQueue(ApplicationDbContext database) : IJobQueue
{
    public async Task<Guid> EnqueueAsync(
        Guid mailboxId,
        string ownerUserId,
        SyncJobType type,
        CancellationToken cancellationToken)
    {
        var currentTransaction = database.Database.CurrentTransaction;
        if (currentTransaction is not null)
        {
            return await EnqueueWithinTransactionAsync(
                mailboxId,
                ownerUserId,
                type,
                cancellationToken);
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var jobId = await EnqueueWithinTransactionAsync(mailboxId, ownerUserId, type, cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return jobId;
    }

    private async Task<Guid> EnqueueWithinTransactionAsync(
        Guid mailboxId,
        string ownerUserId,
        SyncJobType type,
        CancellationToken cancellationToken)
    {
        var mailboxExists = await database.Mailboxes.AnyAsync(
            mailbox => mailbox.Id == mailboxId && mailbox.OwnerUserId == ownerUserId,
            cancellationToken);
        if (!mailboxExists)
        {
            throw new InvalidOperationException("The mailbox does not belong to the requesting user.");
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
                return existingJob.Id;
            }

            throw new ActiveMailboxJobException(existingJob.Id, existingJob.Type);
        }

        var job = new SyncJob
        {
            MailboxId = mailboxId,
            RequestedByUserId = ownerUserId,
            Type = type,
            Status = SyncJobStatus.Queued,
        };
        database.SyncJobs.Add(job);
        await database.SaveChangesAsync(cancellationToken);
        return job.Id;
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

    public async Task<int> RequeueExpiredRunningJobsAsync(CancellationToken cancellationToken)
    {
        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        var now = DateTimeOffset.UtcNow;
        var runningJobs = await database.SyncJobs
            .Where(job => job.Status == SyncJobStatus.Running)
            .ToListAsync(cancellationToken);
        var expiredJobs = runningJobs
            .Where(job => job.LeaseExpiresAt is not null && job.LeaseExpiresAt <= now)
            .ToArray();

        foreach (var job in expiredJobs)
        {
            job.Status = SyncJobStatus.Queued;
            job.StartedAt = null;
            job.LeaseExpiresAt = null;
            job.CompletedAt = null;
            job.ErrorSummary = null;
        }

        if (expiredJobs.Length > 0)
        {
            await database.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return expiredJobs.Length;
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
                .SetProperty(job => job.LeaseExpiresAt, DateTimeOffset.UtcNow.AddHours(1)),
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
