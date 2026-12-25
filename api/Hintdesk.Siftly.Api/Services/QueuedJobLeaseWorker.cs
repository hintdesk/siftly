namespace Hintdesk.Siftly.Api.Services;

public sealed class QueuedJobLeaseWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<QueuedJobLeaseWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
                await queue.RenewQueuedLeasesAsync(stoppingToken);
                var expiredJobs = await queue.FailExpiredRunningJobsAsync(stoppingToken);
                if (expiredJobs > 0)
                {
                    logger.LogWarning("Marked {Count} expired sync jobs as failed.", expiredJobs);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogError(exception, "Could not maintain sync job leases.");
            }
            await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken);
        }
    }
}
