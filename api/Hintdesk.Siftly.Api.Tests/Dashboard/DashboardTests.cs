using System.Net;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Dashboard;

public sealed class DashboardTests
{
    [Fact]
    public async Task ReturnsSelectedMailboxCountsIncludingMultipleLabelsAndZeroCategories()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var (mailboxId, otherMailboxId, categoryIds) =
            await CreateTwoMailboxesWithLabelsAsync(factory, owner.Id);
        using var client = CreateUserClient(factory, owner.Id);

        using var response = await client.GetAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        Assert.Equal(mailboxId, root.GetProperty("mailboxId").GetGuid());
        Assert.Equal(2, root.GetProperty("totalEmails").GetInt32());
        var counts = root.GetProperty("categories")
            .EnumerateArray()
            .ToDictionary(
                category => category.GetProperty("categoryId").GetGuid(),
                category => category.GetProperty("count").GetInt32());
        Assert.Equal(3, counts.Count);
        Assert.Equal(2, counts[categoryIds.Billing]);
        Assert.Equal(1, counts[categoryIds.Technical]);
        Assert.Equal(0, counts[categoryIds.Other]);
        Assert.NotEqual(mailboxId, otherMailboxId);
    }

    [Fact]
    public async Task RejectsMailboxOwnedByAnotherUser()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var other = await factory.CreateUserAsync("other@example.test", "StrongPassword123!", "User");
        var foreignMailboxId = await CreateMailboxAsync(factory, other.Id);
        using var client = CreateUserClient(factory, owner.Id);

        using var response = await client.GetAsync(
            $"/api/dashboard/mailboxes/{foreignMailboxId}/categories");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static HttpClient CreateUserClient(TestWebApplicationFactory factory, string userId)
    {
        var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", userId);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");
        return client;
    }

    private static async Task<(Guid MailboxId, Guid OtherMailboxId, CategoryIds CategoryIds)>
        CreateTwoMailboxesWithLabelsAsync(TestWebApplicationFactory factory, string ownerUserId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var group = new CategoryGroup { OwnerUserId = ownerUserId, Name = "Support" };
        var billing = new Category { Name = "Billing", CategoryGroup = group };
        var technical = new Category { Name = "Technical", CategoryGroup = group };
        var other = new Category { Name = "Other", CategoryGroup = group };
        var mailbox = CreateMailbox(ownerUserId, "Primary", group);
        var otherMailbox = CreateMailbox(ownerUserId, "Secondary", group);
        var primaryEmailOne = CreateEmail(mailbox, 1, "First primary email");
        var primaryEmailTwo = CreateEmail(mailbox, 2, "Second primary email");
        var secondaryEmail = CreateEmail(otherMailbox, 1, "Secondary mailbox email");
        primaryEmailOne.Labels.Add(CreateLabel(primaryEmailOne, billing));
        primaryEmailOne.Labels.Add(CreateLabel(primaryEmailOne, technical));
        primaryEmailTwo.Labels.Add(CreateLabel(primaryEmailTwo, billing));
        secondaryEmail.Labels.Add(CreateLabel(secondaryEmail, billing));
        database.AddRange(
            group,
            billing,
            technical,
            other,
            mailbox,
            otherMailbox,
            primaryEmailOne,
            primaryEmailTwo,
            secondaryEmail);
        await database.SaveChangesAsync();

        return (
            mailbox.Id,
            otherMailbox.Id,
            new CategoryIds(billing.Id, technical.Id, other.Id));
    }

    private static async Task<Guid> CreateMailboxAsync(
        TestWebApplicationFactory factory,
        string ownerUserId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var mailbox = new Mailbox
        {
            OwnerUserId = ownerUserId,
            Name = "Foreign mailbox",
            Host = "imap.example.test",
            Port = 993,
            Username = ownerUserId,
            EncryptedPassword = "encrypted",
        };
        database.Mailboxes.Add(mailbox);
        await database.SaveChangesAsync();
        return mailbox.Id;
    }

    private static Mailbox CreateMailbox(
        string ownerUserId,
        string name,
        CategoryGroup group)
    {
        var mailbox = new Mailbox
        {
            OwnerUserId = ownerUserId,
            Name = name,
            Host = "imap.example.test",
            Port = 993,
            Username = ownerUserId,
            EncryptedPassword = "encrypted",
        };
        mailbox.GroupAssignments.Add(new MailboxGroupAssignment
        {
            Mailbox = mailbox,
            CategoryGroup = group,
        });
        return mailbox;
    }

    private static EmailMessage CreateEmail(Mailbox mailbox, uint uid, string subject) =>
        new()
        {
            Mailbox = mailbox,
            UidValidity = 1,
            ImapUid = uid,
            Sender = "sender@example.test",
            Subject = subject,
            TextBody = "Email body",
            ReceivedAt = DateTimeOffset.UtcNow,
            ClassificationStatus = EmailClassificationStatus.Classified,
        };

    private static EmailLabel CreateLabel(EmailMessage email, Category category) =>
        new()
        {
            EmailMessage = email,
            Category = category,
            Probability = 0.8m,
            ModelName = "Microsoft-Decision-1.1",
        };

    private sealed record CategoryIds(Guid Billing, Guid Technical, Guid Other);
}
