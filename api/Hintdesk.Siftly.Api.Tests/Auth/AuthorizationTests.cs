using System.Net;
using System.Net.Http.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Auth;

public class AuthorizationTests
{
    [Fact]
    public async Task MutatingRequestsRequireAntiforgeryToken()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "admin-1");
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/users")
        {
            Content = JsonContent.Create(new
            {
                username = "other",
                displayName = "Other user",
                password = "StrongPassword123!",
            }),
        };

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task UserCannotCreateAccounts()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "user-1");
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");

        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/users")
        {
            Content = JsonContent.Create(new
            {
                username = "other",
                displayName = "Other user",
                password = "StrongPassword123!",
            }),
        };
        request.Headers.Add("X-CSRF-TOKEN", token);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task AdminCannotAccessMailbox()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "admin-1");
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");

        var response = await client.GetAsync("/api/mailboxes");

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task ForeignOwnerCannotReadMailbox()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var other = await factory.CreateUserAsync("other@example.test", "StrongPassword123!", "User");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var mailbox = new Mailbox
        {
            OwnerUserId = owner.Id,
            Name = "Private inbox",
            Host = "imap.example.test",
            Port = 993,
            Username = owner.Email!,
            EncryptedPassword = "encrypted",
        };
        database.Mailboxes.Add(mailbox);
        await database.SaveChangesAsync();
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", other.Id);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");

        var response = await client.GetAsync($"/api/mailboxes/{mailbox.Id}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }
}
