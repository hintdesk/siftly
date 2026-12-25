using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public interface IJobQueue
{
    Task<Guid> EnqueueAsync(
        Guid mailboxId,
        string password,
        SyncJobType type,
        CancellationToken cancellationToken);

    Task<SyncJob?> ClaimNextAsync(TimeSpan leaseDuration, CancellationToken cancellationToken);

    Task<int> FailExpiredRunningJobsAsync(CancellationToken cancellationToken);

    Task RenewQueuedLeasesAsync(CancellationToken cancellationToken);

    Task RenewLeaseAsync(Guid jobId, TimeSpan leaseDuration, CancellationToken cancellationToken);

    Task UpdateProgressAsync(
        Guid jobId,
        int completedItems,
        int? totalItems,
        CancellationToken cancellationToken);

    Task CompleteAsync(
        Guid jobId,
        SyncJobStatus status,
        string? errorSummary,
        CancellationToken cancellationToken);
}
