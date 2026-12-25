using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public sealed class InitialImportJobHandler(EmailSyncProcessor processor) : ISyncJobHandler
{
    public SyncJobType Type => SyncJobType.InitialImport;

    public async Task ExecuteAsync(
        SyncJob job,
        string password,
        Func<int, int?, CancellationToken, Task> reportProgress,
        CancellationToken cancellationToken)
    {
        var result = await processor.ProcessAsync(job, password, reportProgress, cancellationToken);
        if (result.ClassificationFailures > 0)
        {
            throw new EmailClassificationFailedException(result.FoundrySettingsMissing);
        }
    }
}
