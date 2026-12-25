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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var other = await factory.CreateMailboxAsync("other@example.test");
        var foreignMailboxId = other.Id;
        using var client = CreateUserClient(factory, owner.Id);

        using var response = await client.GetAsync(
            $"/api/dashboard/mailboxes/{foreignMailboxId}/categories");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task CategoryEmailsAreFilteredAndPagedNewestFirst()
    {
        using var factory = new TestWebApplicationFactory(useUtcReceivedAt: true);
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, categoryIds) = await CreateTwoMailboxesWithLabelsAsync(factory, owner.Id);
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var mailbox = await database.Mailboxes.SingleAsync(item => item.Id == mailboxId);
            foreach (var existing in await database.EmailMessages.Where(item => item.MailboxId == mailboxId).ToListAsync())
            {
                existing.ReceivedAt = new DateTimeOffset(2026, 1, (int)existing.ImapUid, 0, 0, 0, TimeSpan.Zero);
            }
            for (uint i = 3; i <= 13; i++)
            {
                var email = CreateEmail(mailbox, i, $"Message {i}");
                email.ReceivedAt = new DateTimeOffset(2026, 1, (int)i, 0, 0, 0, TimeSpan.Zero);
                email.Labels.Add(new EmailLabel { CategoryId = categoryIds.Billing, ModelName = "test" });
                database.EmailMessages.Add(email);
            }
            await database.SaveChangesAsync();
        }
        using var client = CreateUserClient(factory, owner.Id);

        using var response = await client.GetAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{categoryIds.Billing}/emails?page=1");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = body.RootElement;
        Assert.Equal(13, root.GetProperty("totalCount").GetInt32());
        var emails = root.GetProperty("emails").EnumerateArray().ToArray();
        Assert.Equal(10, emails.Length);
        Assert.Equal("Message 13", emails[0].GetProperty("subject").GetString());
        Assert.Equal("sender@example.test", emails[0].GetProperty("sender").GetString());
        Assert.Equal("Email body", emails[0].GetProperty("textBody").GetString());
        Assert.Equal("Message 4", emails[9].GetProperty("subject").GetString());

        using var next = await client.GetAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{categoryIds.Billing}/emails?page=2");
        using var nextBody = JsonDocument.Parse(await next.Content.ReadAsStringAsync());
        Assert.Equal(new[] { "Message 3", "Second primary email", "First primary email" },
            nextBody.RootElement.GetProperty("emails").EnumerateArray()
                .Select(email => email.GetProperty("subject").GetString()).ToArray());
    }

    [Fact]
    public async Task CategoryEmailsRejectForeignMailboxAndInvalidPage()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var other = await factory.CreateMailboxAsync("other@example.test");
        var (mailboxId, _, categories) = await CreateTwoMailboxesWithLabelsAsync(factory, owner.Id);
        using var foreignClient = CreateUserClient(factory, other.Id);
        using var ownerClient = CreateUserClient(factory, owner.Id);

        using var foreignResponse = await foreignClient.GetAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{categories.Billing}/emails?page=1");
        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
        var (foreignMailboxId, _, foreignCategories) = await CreateTwoMailboxesWithLabelsAsync(factory, other.Id);
        using var foreignCategoryResponse = await ownerClient.GetAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{foreignCategories.Billing}/emails?page=1");
        Assert.Equal(HttpStatusCode.NotFound, foreignCategoryResponse.StatusCode);
        Assert.NotEqual(mailboxId, foreignMailboxId);
        using var invalidResponse = await ownerClient.GetAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{categories.Billing}/emails?page=0");
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);
    }

    private static HttpClient CreateUserClient(TestWebApplicationFactory factory, Guid mailboxId)
    {
        var client = factory.CreateHttpsClient();
        factory.Authorize(client, mailboxId);
        return client;
    }

    private static async Task<(Guid MailboxId, Guid OtherMailboxId, CategoryIds CategoryIds)>
        CreateTwoMailboxesWithLabelsAsync(TestWebApplicationFactory factory, Guid mailboxId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var group = new CategoryGroup { MailboxId = mailboxId, Name = "Support" };
        var billing = new Category { Name = "Billing", CategoryGroup = group };
        var technical = new Category { Name = "Technical", CategoryGroup = group };
        var other = new Category { Name = "Other", CategoryGroup = group };
        var mailbox = await database.Mailboxes.SingleAsync(item => item.Id == mailboxId);
        mailbox.GroupAssignments.Add(new MailboxGroupAssignment { Mailbox = mailbox, CategoryGroup = group });
        var otherMailbox = new Mailbox { Name = $"Secondary-{mailboxId}", Host = "imap.example.test", Port = 993, Username = "other" };
        var otherGroup = new CategoryGroup { Mailbox = otherMailbox, Name = "Support" };
        var otherBilling = new Category { Name = "Billing", CategoryGroup = otherGroup };
        otherMailbox.GroupAssignments.Add(new MailboxGroupAssignment { Mailbox = otherMailbox, CategoryGroup = otherGroup });
        var primaryEmailOne = CreateEmail(mailbox, 1, "First primary email");
        var primaryEmailTwo = CreateEmail(mailbox, 2, "Second primary email");
        var secondaryEmail = CreateEmail(otherMailbox, 1, "Secondary mailbox email");
        primaryEmailOne.Labels.Add(CreateLabel(primaryEmailOne, billing));
        primaryEmailOne.Labels.Add(CreateLabel(primaryEmailOne, technical));
        primaryEmailTwo.Labels.Add(CreateLabel(primaryEmailTwo, billing));
        secondaryEmail.Labels.Add(CreateLabel(secondaryEmail, otherBilling));
        database.AddRange(
            group,
            billing,
            technical,
            other,
            otherMailbox,
            otherGroup,
            otherBilling,
            primaryEmailOne,
            primaryEmailTwo,
            secondaryEmail);
        await database.SaveChangesAsync();

        return (
            mailbox.Id,
            otherMailbox.Id,
            new CategoryIds(billing.Id, technical.Id, other.Id));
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
