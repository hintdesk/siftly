using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Categories;

public class CategoryGroupAuthorizationTests
{
    [Fact]
    public async Task OwnerCanManageGroupsAndCategoriesButOtherUsersCannot()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var other = await factory.CreateUserAsync("other@example.test", "StrongPassword123!", "User");
        using var ownerClient = CreateClient(factory, owner.Id);
        using var otherClient = CreateClient(factory, other.Id);

        var groupId = await CreateGroupAsync(factory, ownerClient, "Operations");
        var ownerGroups = await ownerClient.GetFromJsonAsync<JsonElement[]>("/api/category-groups");
        var otherGroups = await otherClient.GetFromJsonAsync<JsonElement[]>("/api/category-groups");
        var ownerUpdate = await SendMutationAsync(
            factory,
            ownerClient,
            HttpMethod.Put,
            $"/api/category-groups/{groupId}",
            new { name = "Operations team" });
        var foreignUpdate = await SendMutationAsync(
            factory,
            otherClient,
            HttpMethod.Put,
            $"/api/category-groups/{groupId}",
            new { name = "Changed" });
        var categoryId = await CreateCategoryAsync(factory, ownerClient, groupId, "Urgent");
        var foreignCategoryDelete = await SendMutationAsync(
            factory,
            otherClient,
            HttpMethod.Delete,
            $"/api/category-groups/{groupId}/categories/{categoryId}");
        var ownerCategoryUpdate = await SendMutationAsync(
            factory,
            ownerClient,
            HttpMethod.Put,
            $"/api/category-groups/{groupId}/categories/{categoryId}",
            new { name = "Important", description = "Requires prompt handling" });
        var anotherCategoryId = await CreateCategoryAsync(factory, ownerClient, groupId, "Routine");
        var ownerCategoryDelete = await SendMutationAsync(
            factory,
            ownerClient,
            HttpMethod.Delete,
            $"/api/category-groups/{groupId}/categories/{anotherCategoryId}");
        var ownerGroupDelete = await SendMutationAsync(
            factory,
            ownerClient,
            HttpMethod.Delete,
            $"/api/category-groups/{groupId}");

        Assert.Single(ownerGroups!);
        Assert.Empty(otherGroups!);
        Assert.Equal(HttpStatusCode.NoContent, ownerUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, foreignCategoryDelete.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, ownerCategoryUpdate.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, ownerCategoryDelete.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, ownerGroupDelete.StatusCode);
    }

    [Fact]
    public async Task CannotAssignForeignGroup()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var other = await factory.CreateUserAsync("other@example.test", "StrongPassword123!", "User");
        using var ownerClient = CreateClient(factory, owner.Id);
        using var otherClient = CreateClient(factory, other.Id);

        var mailboxId = await CreateMailboxAsync(factory, owner.Id, "Inbox");
        var foreignGroupId = await CreateGroupAsync(factory, otherClient, "Private group");
        var response = await SendMutationAsync(
            factory,
            ownerClient,
            HttpMethod.Post,
            $"/api/category-groups/{foreignGroupId}/mailboxes/{mailboxId}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task MailboxCanHaveMultipleGroupsAssigned()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        using var client = CreateClient(factory, owner.Id);

        var mailboxId = await CreateMailboxAsync(factory, owner.Id, "Inbox");
        var firstGroupId = await CreateGroupAsync(factory, client, "Operations");
        var secondGroupId = await CreateGroupAsync(factory, client, "Finance");
        var firstResponse = await SendMutationAsync(
            factory,
            client,
            HttpMethod.Post,
            $"/api/category-groups/{firstGroupId}/mailboxes/{mailboxId}");
        var secondResponse = await SendMutationAsync(
            factory,
            client,
            HttpMethod.Post,
            $"/api/category-groups/{secondGroupId}/mailboxes/{mailboxId}");

        using var scope = factory.Services.CreateScope();
        var assignments = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .MailboxGroupAssignments
            .Where(assignment => assignment.MailboxId == mailboxId)
            .ToListAsync();

        Assert.Equal(HttpStatusCode.NoContent, firstResponse.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, secondResponse.StatusCode);
        Assert.Equal(2, assignments.Count);
    }

    private static HttpClient CreateClient(TestWebApplicationFactory factory, string userId)
    {
        var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", userId);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");
        return client;
    }

    private static async Task<Guid> CreateGroupAsync(
        TestWebApplicationFactory factory,
        HttpClient client,
        string name)
    {
        var response = await SendMutationAsync(
            factory,
            client,
            HttpMethod.Post,
            "/api/category-groups",
            new { name });
        response.EnsureSuccessStatusCode();
        return await ReadIdAsync(response);
    }

    private static async Task<Guid> CreateCategoryAsync(
        TestWebApplicationFactory factory,
        HttpClient client,
        Guid groupId,
        string name)
    {
        var response = await SendMutationAsync(
            factory,
            client,
            HttpMethod.Post,
            $"/api/category-groups/{groupId}/categories",
            new { name, description = "Initial description" });
        response.EnsureSuccessStatusCode();
        return await ReadIdAsync(response);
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

    private static async Task<HttpResponseMessage> SendMutationAsync(
        TestWebApplicationFactory factory,
        HttpClient client,
        HttpMethod method,
        string path,
        object? body = null)
    {
        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(method, path);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }

    private static async Task<Guid> ReadIdAsync(HttpResponseMessage response)
    {
        using var document = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return document.RootElement.GetProperty("id").GetGuid();
    }
}
