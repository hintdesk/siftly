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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var other = await factory.CreateMailboxAsync("other@example.test");
        var ownerMailboxId = owner.Id;
        var otherMailboxId = other.Id;
        using var scope = factory.Services.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
        var ownerJobId = await queue.EnqueueAsync(
            ownerMailboxId,
            "app-secret",
            SyncJobType.InitialImport,
            CancellationToken.None);
        var foreignJobId = await queue.EnqueueAsync(
            otherMailboxId,
            "app-secret",
            SyncJobType.InitialImport,
            CancellationToken.None);
        using var client = factory.CreateHttpsClient();
        factory.Authorize(client, owner.Id);

        var ownResponse = await client.GetAsync($"/api/sync-jobs/{ownerJobId}");
        var foreignResponse = await client.GetAsync($"/api/sync-jobs/{foreignJobId}");

        Assert.Equal(HttpStatusCode.OK, ownResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
    }

}
