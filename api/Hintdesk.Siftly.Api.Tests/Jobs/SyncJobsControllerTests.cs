using System.Net;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Jobs;

public class SyncJobsControllerTests
{
    [Fact]
    public async Task OwnerCannotReadForeignJob()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var other = await factory.CreateUserAsync("other@example.test", "StrongPassword123!", "User");
        var ownerMailboxId = await CreateMailboxAsync(factory, owner.Id, "Owner inbox");
        var otherMailboxId = await CreateMailboxAsync(factory, other.Id, "Other inbox");
        using var scope = factory.Services.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
        var ownerJobId = await queue.EnqueueAsync(
            ownerMailboxId,
            owner.Id,
            SyncJobType.InitialImport,
            CancellationToken.None);
        var foreignJobId = await queue.EnqueueAsync(
            otherMailboxId,
            other.Id,
            SyncJobType.InitialImport,
            CancellationToken.None);
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", owner.Id);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");

        var ownResponse = await client.GetAsync($"/api/sync-jobs/{ownerJobId}");
        var foreignResponse = await client.GetAsync($"/api/sync-jobs/{foreignJobId}");

        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
    }

    private static async Task<Guid> CreateMailboxAsync(
        TestWebApplicationFactory factory,
        string ownerUserId,
        string name)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var mailbox = new Mailbox
        {
            OwnerUserId = ownerUserId,
            Name = name,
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
