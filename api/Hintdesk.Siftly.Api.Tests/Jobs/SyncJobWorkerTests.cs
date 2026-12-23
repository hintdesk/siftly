using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Jobs;

public class SyncJobWorkerTests
{
    [Fact]
    public async Task RunsAtMostOneActiveJobPerMailbox()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = new SqlJobQueue(database);

        var firstJobId = await queue.EnqueueAsync(
            mailboxId,
            owner.Id,
            SyncJobType.InitialImport,
            CancellationToken.None);
        var claimedJob = await queue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None);
        var duplicateJobId = await queue.EnqueueAsync(
            mailboxId,
            owner.Id,
            SyncJobType.InitialImport,
            CancellationToken.None);
        var exception = await Assert.ThrowsAsync<ActiveMailboxJobException>(() => queue.EnqueueAsync(
            mailboxId,
            owner.Id,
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
    public async Task RequeuesExpiredRunningJob()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = new SqlJobQueue(database);
        var jobId = await queue.EnqueueAsync(
            mailboxId,
            owner.Id,
            SyncJobType.InitialImport,
            CancellationToken.None);
        await database.SyncJobs
            .Where(job => job.Id == jobId)
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(job => job.Status, SyncJobStatus.Running)
                .SetProperty(job => job.LeaseExpiresAt, DateTimeOffset.UtcNow.AddMinutes(-1))
                .SetProperty(job => job.StartedAt, DateTimeOffset.UtcNow.AddMinutes(-2)));
        database.ChangeTracker.Clear();

        var requeuedCount = await queue.RequeueExpiredRunningJobsAsync(CancellationToken.None);
        var requeuedJob = await database.SyncJobs
            .AsNoTracking()
            .SingleAsync(job => job.Id == jobId);
        var claimedJob = await queue.ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None);

        Assert.Equal(1, requeuedCount);
        Assert.Equal(SyncJobStatus.Queued, requeuedJob.Status);
        Assert.Null(requeuedJob.LeaseExpiresAt);
        Assert.NotNull(claimedJob);
        Assert.Equal(jobId, claimedJob.Id);
    }

    [Fact]
    public async Task PersistsProgressAndCompletion()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = new SqlJobQueue(database);
        var jobId = await queue.EnqueueAsync(
            mailboxId,
            owner.Id,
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

    private static async Task<Guid> CreateMailboxAsync(TestWebApplicationFactory factory, string ownerUserId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var mailbox = new Mailbox
        {
            OwnerUserId = ownerUserId,
            Name = "Inbox",
            Host = "imap.example.test",
            Port = 993,
            Username = ownerUserId,
            EncryptedPassword = "encrypted",
        };
        database.Mailboxes.Add(mailbox);
        await database.SaveChangesAsync();
        return mailbox.Id;
    }
}
