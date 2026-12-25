using Hintdesk.Siftly.Api.Models;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Hintdesk.Siftly.Api.Services;

public sealed class SyncJobWorker(
    IServiceScopeFactory scopeFactory,
    ILogger<SyncJobWorker> logger,
    TransientJobCredentials credentials) : BackgroundService
{
    private static readonly TimeSpan LeaseDuration = TimeSpan.FromMinutes(2);
    private static readonly TimeSpan LeaseRenewalInterval = TimeSpan.FromSeconds(30);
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
            SyncJob? job;
            try
            {
                job = await queue.ClaimNextAsync(LeaseDuration, stoppingToken);
            }
            catch (Exception exception) when (PostgresConcurrency.IsSerializationFailure(exception))
            {
                logger.LogWarning("A sync job claim conflicted with another worker; retrying.");
                await Task.Delay(PollInterval, stoppingToken);
                continue;
            }
            if (job is null)
            {
                await Task.Delay(PollInterval, stoppingToken);
                continue;
            }

            var handler = handlers.SingleOrDefault(candidate => candidate.Type == job.Type);
            if (handler is null)
            {
                credentials.Remove(job.Id);
                await queue.CompleteAsync(
                    job.Id,
                    SyncJobStatus.Failed,
                    "No processing handler is registered for this job type.",
                    stoppingToken);
                continue;
            }

            if (!credentials.TryTake(job.Id, out var password))
            {
                await queue.CompleteAsync(job.Id, SyncJobStatus.Failed,
                    "Mailbox credentials are no longer available. Unlock the mailbox and retry.", stoppingToken);
                continue;
            }

            using var jobCancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            var heartbeat = MaintainLeaseAsync(job.Id, jobCancellation);
            Exception? failure = null;
            try
            {
                await handler.ExecuteAsync(
                    job,
                    password,
                    async (completedItems, totalItems, cancellationToken) =>
                    {
                        await queue.UpdateProgressAsync(
                            job.Id,
                            completedItems,
                            totalItems,
                            cancellationToken);
                    },
                    jobCancellation.Token);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                failure = exception;
            }
            finally
            {
                await jobCancellation.CancelAsync();
                try
                {
                    await heartbeat;
                }
                catch (OperationCanceledException) when (jobCancellation.IsCancellationRequested)
                {
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "Could not renew the lease for sync job {JobId}.", job.Id);
                    failure ??= exception;
                }
            }

            if (failure is not null)
            {
                logger.LogError("Sync job {JobId} failed with {ExceptionType}.", job.Id, failure.GetType().Name);
            }

            try
            {
                await queue.CompleteAsync(
                    job.Id,
                    failure is null ? SyncJobStatus.Succeeded : SyncJobStatus.Failed,
                    failure is null ? null :
                        failure is EmailClassificationFailedException or FoundryConfigurationMissingException or MailboxBodyPasswordException
                            ? failure.Message
                            : "The operation failed. Check API logs for details.",
                    stoppingToken);
            }
            catch (InvalidOperationException exception)
            {
                logger.LogError(exception, "Could not complete sync job {JobId}; its status may have changed.", job.Id);
            }
        }
    }

    private async Task MaintainLeaseAsync(Guid jobId, CancellationTokenSource jobCancellation)
    {
        try
        {
            while (true)
            {
                await Task.Delay(LeaseRenewalInterval, jobCancellation.Token);
                await using var scope = scopeFactory.CreateAsyncScope();
                var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
                await queue.RenewLeaseAsync(jobId, LeaseDuration, jobCancellation.Token);
            }
        }
        catch (OperationCanceledException) when (jobCancellation.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            await jobCancellation.CancelAsync();
            throw;
        }
    }
}
