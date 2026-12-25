using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Hintdesk.Siftly.Api.Tests.Mail;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using System.Reflection;

namespace Hintdesk.Siftly.Api.Tests.Jobs;

public class SyncJobWorkerTests
{
    [Theory]
    [InlineData(1, true)]
    [InlineData(5, false)]
    public async Task EnqueueRetriesSerializationConflictsWithoutLeakingCredentials(int conflicts, bool succeeds)
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var interceptor = new SerializationConflictInterceptor();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection)
            .AddInterceptors(interceptor)
            .Options;
        await using var database = new ApplicationDbContext(options);
        await database.Database.EnsureCreatedAsync();
        var mailbox = new Mailbox { Name = "Inbox", Host = "imap.example.test", Username = "user", Port = 993 };
        database.Mailboxes.Add(mailbox);
        await database.SaveChangesAsync();
        interceptor.RemainingConflicts = conflicts;
        var credentials = new TransientJobCredentials();
        var queue = new SqlJobQueue(database, credentials);

        if (succeeds)
        {
            var id = await queue.EnqueueAsync(mailbox.Id, "app-secret", SyncJobType.Sync, CancellationToken.None);
            Assert.Equal(id, Assert.Single(credentials.JobIds()));
            Assert.True(credentials.TryTake(id, out var password));
            Assert.Equal("app-secret", password);
            Assert.Equal(id, (await database.SyncJobs.AsNoTracking().SingleAsync()).Id);
        }
        else
        {
            await Assert.ThrowsAsync<InvalidOperationException>(
                () => queue.EnqueueAsync(mailbox.Id, "app-secret", SyncJobType.Sync, CancellationToken.None));
            Assert.Empty(credentials.JobIds());
            Assert.Empty(await database.SyncJobs.AsNoTracking().ToListAsync());
        }
        Assert.Equal(0, interceptor.RemainingConflicts);
    }

    [Fact]
    public async Task QueuedLeaseRenewalDoesNotPruneOldCredentialsAfterClaim()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Inbox");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var credentials = new TransientJobCredentials();
        var queue = new SqlJobQueue(database, credentials);
        var id = await queue.EnqueueAsync(mailbox.Id, "app-secret", SyncJobType.Sync, CancellationToken.None);

        // Age the in-memory entry without waiting five minutes or modifying production timekeeping.
        var entries = typeof(TransientJobCredentials)
            .GetField("_entries", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(credentials)!;
        var entryType = typeof(TransientJobCredentials).GetNestedType("Entry", BindingFlags.NonPublic)!;
        var oldEntry = Activator.CreateInstance(entryType, "app-secret", DateTimeOffset.UtcNow.AddMinutes(-6));
        entries.GetType().GetProperty("Item")!.SetValue(entries, oldEntry, [id]);

        Assert.NotNull(await queue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None));
        await queue.RenewQueuedLeasesAsync(CancellationToken.None);

        Assert.True(credentials.TryTake(id, out var password));
        Assert.Equal("app-secret", password);
    }

    [Fact]
    public async Task ReplicaCannotClaimAnotherReplicasQueuedJob()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Inbox");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var firstCredentials = new TransientJobCredentials();
        var secondCredentials = new TransientJobCredentials();
        var firstQueue = new SqlJobQueue(database, firstCredentials);
        var secondQueue = new SqlJobQueue(database, secondCredentials);
        var id = await firstQueue.EnqueueAsync(mailbox.Id, "app-secret", SyncJobType.Sync, CancellationToken.None);

        Assert.Null(await secondQueue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None));
        Assert.Equal(id, (await firstQueue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None))?.Id);
    }

    [Theory]
    [InlineData(SyncJobStatus.Queued)]
    [InlineData(SyncJobStatus.Running)]
    public async Task ExpiredJobsFailInsteadOfBeingRetried(SyncJobStatus status)
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Inbox");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
        var id = await queue.EnqueueAsync(mailbox.Id, "app-secret", SyncJobType.Sync, CancellationToken.None);
        await database.SyncJobs.Where(job => job.Id == id).ExecuteUpdateAsync(updates => updates
            .SetProperty(job => job.Status, status)
            .SetProperty(job => job.LeaseExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1)));
        database.ChangeTracker.Clear();

        Assert.Equal(1, await queue.FailExpiredRunningJobsAsync(CancellationToken.None));
        Assert.Equal(SyncJobStatus.Failed, (await database.SyncJobs.AsNoTracking().SingleAsync()).Status);
        Assert.Null(await queue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None));
    }

    [Fact]
    public async Task MissingCredentialsFailClaimedJobWithoutExecutingHandler()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Inbox");
        var credentials = factory.Services.GetRequiredService<TransientJobCredentials>();
        Guid id;
        using (var scope = factory.Services.CreateScope())
        {
            id = await scope.ServiceProvider.GetRequiredService<IJobQueue>()
                .EnqueueAsync(mailbox.Id, "app-secret", SyncJobType.Sync, CancellationToken.None);
        }
        credentials.Remove(id);
        using var worker = new SyncJobWorker(
            factory.Services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<SyncJobWorker>.Instance, credentials);
        await worker.StartAsync(CancellationToken.None);
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (true)
            {
                using var scope = factory.Services.CreateScope();
                var job = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                    .SyncJobs.AsNoTracking().SingleAsync(item => item.Id == id);
                if (job.Status == SyncJobStatus.Failed)
                {
                    Assert.Contains("credentials", job.ErrorSummary!, StringComparison.OrdinalIgnoreCase);
                    break;
                }
                await Task.Delay(50, timeout.Token);
            }
            using var verify = factory.Services.CreateScope();
            Assert.Null(await verify.ServiceProvider.GetRequiredService<IJobQueue>()
                .ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task RunsAtMostOneActiveJobPerMailbox()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = owner.Id;
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = new SqlJobQueue(database, scope.ServiceProvider.GetRequiredService<TransientJobCredentials>());

        var firstJobId = await queue.EnqueueAsync(
            mailboxId,
            "app-secret",
            SyncJobType.InitialImport,
            CancellationToken.None);
        var claimedJob = await queue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None);
        var duplicateJobId = await queue.EnqueueAsync(
            mailboxId,
            "app-secret",
            SyncJobType.InitialImport,
            CancellationToken.None);
        var exception = await Assert.ThrowsAsync<ActiveMailboxJobException>(() => queue.EnqueueAsync(
            mailboxId,
            "app-secret",
            SyncJobType.Sync,
            CancellationToken.None));
        var secondClaim = await queue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None);
        var activeJobs = await database.SyncJobs
            .Where(job => job.MailboxId == mailboxId &&
                (job.Status == SyncJobStatus.Queued || job.Status == SyncJobStatus.Running))
            .CountAsync();

        Assert.Equal(firstJobId, claimedJob?.Id);
        Assert.Equal(firstJobId, duplicateJobId);
        Assert.Equal(firstJobId, exception.ActiveJobId);
        Assert.Equal(SyncJobType.InitialImport, exception.ActiveJobType);
        Assert.Null(secondClaim);
        Assert.Equal(1, activeJobs);
    }

    [Fact]
    public async Task FailsExpiredRunningJobWithoutRequeueing()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = owner.Id;
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = new SqlJobQueue(database, scope.ServiceProvider.GetRequiredService<TransientJobCredentials>());
        var jobId = await queue.EnqueueAsync(
            mailboxId,
            "app-secret",
            SyncJobType.InitialImport,
            CancellationToken.None);
        await database.SyncJobs
            .Where(job => job.Id == jobId)
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(job => job.Status, SyncJobStatus.Running)
                .SetProperty(job => job.LeaseExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))
                .SetProperty(job => job.StartedAt, DateTimeOffset.UtcNow.AddMinutes(-2)));
        database.ChangeTracker.Clear();

        var expiredCount = await queue.FailExpiredRunningJobsAsync(CancellationToken.None);
        var expiredJob = await database.SyncJobs
            .AsNoTracking()
            .SingleAsync(job => job.Id == jobId);
        var claimedJob = await queue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None);

        Assert.Equal(1, expiredCount);
        Assert.Equal(SyncJobStatus.Failed, expiredJob.Status);
        Assert.Null(expiredJob.LeaseExpiresAt);
        Assert.NotNull(expiredJob.CompletedAt);
        Assert.False(string.IsNullOrWhiteSpace(expiredJob.ErrorSummary));
        Assert.Null(claimedJob);
    }

    [Fact]
    public async Task PersistsProgressAndCompletion()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = owner.Id;
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = new SqlJobQueue(database, scope.ServiceProvider.GetRequiredService<TransientJobCredentials>());
        var jobId = await queue.EnqueueAsync(
            mailboxId,
            "app-secret",
            SyncJobType.Sync,
            CancellationToken.None);
        await queue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None);
        await queue.UpdateProgressAsync(jobId, 3, 5, CancellationToken.None);
        await queue.CompleteAsync(jobId, SyncJobStatus.Succeeded, null, CancellationToken.None);

        var completedJob = await database.SyncJobs
            .AsNoTracking()
            .SingleAsync(job => job.Id == jobId);

        Assert.Equal(SyncJobStatus.Succeeded, completedJob.Status);
        Assert.Equal(3, completedJob.CompletedItems);
        Assert.Equal(5, completedJob.TotalItems);
        Assert.NotNull(completedJob.CompletedAt);
        Assert.Null(completedJob.LeaseExpiresAt);
    }

    [Fact]
    public async Task RunningJobCanRenewItsLeaseWithoutReportingProgress()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = owner.Id;
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = new SqlJobQueue(database, scope.ServiceProvider.GetRequiredService<TransientJobCredentials>());
        var jobId = await queue.EnqueueAsync(mailboxId, "app-secret", SyncJobType.Sync, CancellationToken.None);
        await queue.ClaimNextAsync(TimeSpan.FromMinutes(1), CancellationToken.None);

        await queue.RenewLeaseAsync(jobId, TimeSpan.FromMinutes(2), CancellationToken.None);

        var job = await database.SyncJobs.AsNoTracking().SingleAsync(item => item.Id == jobId);
        Assert.True(job.LeaseExpiresAt > DateTimeOffset.UtcNow.AddSeconds(90));
    }

    [Fact]
    public async Task WorkerRenewsLeaseWhileImapFetchIsInProgress()
    {
        var imap = new TestImapMailboxClient { BlockFetch = true };
        using var factory = new TestWebApplicationFactory(
            runBackgroundJobs: true,
            configureServices: services =>
            {
                services.AddSingleton<IImapMailboxClient>(imap);
                services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                    (_, _, _) => Task.FromResult<IReadOnlyList<CategoryProbability>>([])));
            });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        Guid jobId;
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var mailbox = await database.Mailboxes.SingleAsync(item => item.Id == owner.Id);
            jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
                mailbox.Id, "mail-password", SyncJobType.InitialImport, CancellationToken.None);
        }

        try
        {
            await imap.FetchStarted.Task.WaitAsync(TimeSpan.FromSeconds(10));
            async Task<DateTimeOffset?> ReadLeaseAsync()
            {
                using var scope = factory.Services.CreateScope();
                return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
                    .SyncJobs.AsNoTracking().Where(job => job.Id == jobId)
                    .Select(job => job.LeaseExpiresAt).SingleAsync();
            }

            var originalLease = await ReadLeaseAsync();
            Assert.NotNull(originalLease);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(40));
            while (await ReadLeaseAsync() <= originalLease)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(250), timeout.Token);
            }
        }
        finally
        {
            imap.ReleaseFetch.TrySetResult();
        }
    }

    [Fact]
    public async Task WorkerRetriesAfterConcurrentClaimSerializationConflict()
    {
        var queue = new ConflictingClaimQueue();
        using var services = new ServiceCollection()
            .AddSingleton<IJobQueue>(queue)
            .AddSingleton<ISyncJobHandler, UnusedJobHandler>()
            .BuildServiceProvider();
        using var worker = new SyncJobWorker(
            services.GetRequiredService<IServiceScopeFactory>(),
            NullLogger<SyncJobWorker>.Instance,
            new TransientJobCredentials());
        await worker.StartAsync(CancellationToken.None);
        try
        {
            await queue.Retried.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally
        {
            await worker.StopAsync(CancellationToken.None);
        }
    }

    private sealed class SerializationConflictInterceptor : SaveChangesInterceptor
    {
        public int RemainingConflicts { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (RemainingConflicts > 0)
            {
                RemainingConflicts--;
                throw new InvalidOperationException("Transient failure",
                    new DbUpdateException("Save failed",
                        new PostgresException("Serialization failure", "ERROR", "ERROR", "40001")));
            }
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }

    private sealed class ConflictingClaimQueue : IJobQueue
    {
        private int _attempts;
        public TaskCompletionSource Retried { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<SyncJob?> ClaimNextAsync(TimeSpan leaseDuration, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _attempts) == 1)
            {
                throw new PostgresException("Serialization conflict", "ERROR", "ERROR", "40001");
            }
            Retried.TrySetResult();
            return Task.FromResult<SyncJob?>(null);
        }

        public Task<int> FailExpiredRunningJobsAsync(CancellationToken cancellationToken) => Task.FromResult(0);
        public Task<Guid> EnqueueAsync(Guid mailboxId, string password, SyncJobType type, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task RenewQueuedLeasesAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task RenewLeaseAsync(Guid jobId, TimeSpan leaseDuration, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task UpdateProgressAsync(Guid jobId, int completedItems, int? totalItems, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task CompleteAsync(Guid jobId, SyncJobStatus status, string? errorSummary, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class UnusedJobHandler : ISyncJobHandler
    {
        public SyncJobType Type => SyncJobType.Sync;
        public Task ExecuteAsync(SyncJob job, string password, Func<int, int?, CancellationToken, Task> reportProgress, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

}
