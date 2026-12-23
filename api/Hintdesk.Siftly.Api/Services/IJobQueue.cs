using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public interface IJobQueue
{
    Task<Guid> EnqueueAsync(
        Guid mailboxId,
        string ownerUserId,
        SyncJobType type,
        CancellationToken cancellationToken);

    Task<SyncJob?> ClaimNextAsync(TimeSpan leaseDuration, CancellationToken cancellationToken);

    Task<int> RequeueExpiredRunningJobsAsync(CancellationToken cancellationToken);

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
