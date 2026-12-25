using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public sealed class ResyncAllJobHandler(ResyncProcessor processor) : ISyncJobHandler
{
    public SyncJobType Type => SyncJobType.ResyncAll;

    public Task ExecuteAsync(
        SyncJob job,
        string password,
        Func<int, int?, CancellationToken, Task> reportProgress,
        CancellationToken cancellationToken) =>
        processor.ProcessAsync(job, password, reportProgress, cancellationToken);
}
