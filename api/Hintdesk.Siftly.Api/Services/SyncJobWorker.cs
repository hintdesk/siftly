using Hintdesk.Siftly.Api.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Hintdesk.Siftly.Api.Services;

public sealed class SyncJobWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<SyncJobWorker> logger) : BackgroundService
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromHours(1);
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var handlers = scope.ServiceProvider.GetServices<ISyncJobHandler>().ToArray();
            if (handlers.Length == 0)
            {
                await Task.Delay(PollInterval, stoppingToken);
                continue;
            }

            var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
            var recoveredJobs = await queue.RequeueExpiredRunningJobsAsync(stoppingToken);
            if (recoveredJobs > 0)
            {
                logger.LogInformation("Requeued {Count} expired sync jobs.", recoveredJobs);
            }

            var job = await queue.ClaimNextAsync(LeaseDuration, stoppingToken);
            if (job is null)
            {
                await Task.Delay(PollInterval, stoppingToken);
                continue;
            }

            var handler = handlers.SingleOrDefault(candidate => candidate.Type == job.Type);
            if (handler is null)
            {
                await queue.CompleteAsync(
                    job.Id,
                    SyncJobStatus.Failed,
                    "No processing handler is registered for this job type.",
                    stoppingToken);
                continue;
            }

            try
            {
                await handler.ExecuteAsync(
                    job,
                    async (completedItems, totalItems, cancellationToken) =>
                    {
                        await queue.UpdateProgressAsync(
                            job.Id,
                            completedItems,
                            totalItems,
                            cancellationToken);
                    },
                    stoppingToken);
                await queue.CompleteAsync(
                    job.Id,
                    SyncJobStatus.Succeeded,
                    errorSummary: null,
                    stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(
                    "Sync job {JobId} failed with {ExceptionType}.",
                    job.Id,
                    exception.GetType().Name);
                await queue.CompleteAsync(
                    job.Id,
                    SyncJobStatus.Failed,
                    exception is EmailClassificationFailedException or FoundryConfigurationMissingException
                        ? exception.Message
                        : "The operation failed. Check API logs for details.",
                    stoppingToken);
            }
        }
    }
}
