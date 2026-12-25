using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public interface ISyncJobHandler
{
    SyncJobType Type { get; }

    Task ExecuteAsync(
        SyncJob job,
        string password,
        Func<int, int?, CancellationToken, Task> reportProgress,
        CancellationToken cancellationToken);
}
