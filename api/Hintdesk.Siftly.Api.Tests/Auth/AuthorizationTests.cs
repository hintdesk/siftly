using System.Net;
using System.Net.Http.Json;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Auth;

public class AuthorizationTests
{
    [Fact]
    public async Task AntiforgeryTokenMustMatchTheAuthenticatedMailbox()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Inbox");
        using var client = factory.CreateHttpsClient();
        var anonymousToken = await factory.GetAntiforgeryTokenAsync(client);
        factory.Authorize(client, mailbox.Id);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", anonymousToken);
        using var rejected = await client.PostAsJsonAsync("/api/category-groups", new { name = "Group" });
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);

        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        var mailboxToken = await factory.GetAntiforgeryTokenAsync(client);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", mailboxToken);
        using var created = await client.PostAsJsonAsync("/api/category-groups", new { name = "Group" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
    }

    [Fact]
    public async Task MutatingRequestsRequireAntiforgeryToken()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Inbox");
        using var client = factory.CreateHttpsClient();
        factory.Authorize(client, mailbox.Id);
        using var response = await client.PostAsJsonAsync("/api/category-groups", new { name = "Group" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("/api/category-groups")]
    [InlineData("/api/foundry-settings")]
    public async Task WorkspaceEndpointsRejectMissingOrInvalidBearerToken(string path)
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
        client.DefaultRequestHeaders.Authorization = new("Bearer", "invalid-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(path)).StatusCode);
    }
}
