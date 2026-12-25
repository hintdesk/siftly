using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Dashboard;

public sealed class DashboardTests
{
    [Fact]
    public async Task CategoryEmailsDecryptUsingPasswordAndRejectWrongPassword()
    {
        using var factory = new TestWebApplicationFactory(useUtcReceivedAt: true);
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, categories) = await CreateTwoMailboxesWithLabelsAsync(factory, mailbox.Id, "correct-password");
        using var client = CreateUserClient(factory, mailboxId);
        var csrf = await factory.GetAntiforgeryTokenAsync(client);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf);
        var url = $"/api/dashboard/mailboxes/{mailboxId}/categories/{categories.Billing}/emails?page=1";

        using var response = await client.PostAsJsonAsync(url, new { password = "correct-password" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.All(body.RootElement.GetProperty("emails").EnumerateArray(),
            email => Assert.Equal("Email body", email.GetProperty("textBody").GetString()));
        using var incorrect = await client.PostAsJsonAsync(url, new { password = "wrong-password" });
        Assert.Equal(HttpStatusCode.Conflict, incorrect.StatusCode);
        Assert.DoesNotContain("Email body", await incorrect.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task CategoryEmailsDoNotReturnUnencryptedBody()
    {
        using var factory = new TestWebApplicationFactory(useUtcReceivedAt: true);
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, categories) = await CreateTwoMailboxesWithLabelsAsync(factory, mailbox.Id);
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var email = await database.EmailMessages.FirstAsync(item => item.MailboxId == mailboxId);
            email.TextBody = "unencrypted body";
            await database.SaveChangesAsync();
        }
        using var client = CreateUserClient(factory, mailboxId);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await factory.GetAntiforgeryTokenAsync(client));

        using var response = await client.PostAsJsonAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{categories.Billing}/emails?page=1",
            new { password = "secret" });

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.DoesNotContain("unencrypted body", await response.Content.ReadAsStringAsync());
    }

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
            using var cipher = new EmailBodyCipher(mailboxId, "secret");
            foreach (var existing in await database.EmailMessages.Where(item => item.MailboxId == mailboxId).ToListAsync())
            {
                existing.ReceivedAt = new DateTimeOffset(2026, 1, (int)existing.ImapUid, 0, 0, 0, TimeSpan.Zero);
            }
            for (uint i = 3; i <= 13; i++)
            {
                var email = CreateEmail(mailbox, i, $"Message {i}", cipher);
                email.ReceivedAt = new DateTimeOffset(2026, 1, (int)i, 0, 0, 0, TimeSpan.Zero);
                email.Labels.Add(new EmailLabel { CategoryId = categoryIds.Billing, ModelName = "test" });
                database.EmailMessages.Add(email);
            }
            await database.SaveChangesAsync();
        }
        using var client = CreateUserClient(factory, owner.Id);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await factory.GetAntiforgeryTokenAsync(client));

        using var response = await client.PostAsJsonAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{categoryIds.Billing}/emails?page=1", new { password = "secret" });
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

        using var next = await client.PostAsJsonAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{categoryIds.Billing}/emails?page=2", new { password = "secret" });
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
        foreignClient.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await factory.GetAntiforgeryTokenAsync(foreignClient));
        ownerClient.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await factory.GetAntiforgeryTokenAsync(ownerClient));

        using var foreignResponse = await foreignClient.PostAsJsonAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{categories.Billing}/emails?page=1", new { password = "secret" });
        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
        var (foreignMailboxId, _, foreignCategories) = await CreateTwoMailboxesWithLabelsAsync(factory, other.Id);
        using var foreignCategoryResponse = await ownerClient.PostAsJsonAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{foreignCategories.Billing}/emails?page=1", new { password = "secret" });
        Assert.Equal(HttpStatusCode.NotFound, foreignCategoryResponse.StatusCode);
        Assert.NotEqual(mailboxId, foreignMailboxId);
        using var invalidResponse = await ownerClient.PostAsJsonAsync(
            $"/api/dashboard/mailboxes/{mailboxId}/categories/{categories.Billing}/emails?page=0", new { password = "secret" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidResponse.StatusCode);
    }

    private static HttpClient CreateUserClient(TestWebApplicationFactory factory, Guid mailboxId)
    {
        var client = factory.CreateHttpsClient();
        factory.Authorize(client, mailboxId);
        return client;
    }

    private static async Task<(Guid MailboxId, Guid OtherMailboxId, CategoryIds CategoryIds)>
        CreateTwoMailboxesWithLabelsAsync(TestWebApplicationFactory factory, Guid mailboxId, string password = "secret")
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
        using var cipher = new EmailBodyCipher(mailbox.Id, password);
        using var otherCipher = new EmailBodyCipher(otherMailbox.Id, password);
        var primaryEmailOne = CreateEmail(mailbox, 1, "First primary email", cipher);
        var primaryEmailTwo = CreateEmail(mailbox, 2, "Second primary email", cipher);
        var secondaryEmail = CreateEmail(otherMailbox, 1, "Secondary mailbox email", otherCipher);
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

    private static EmailMessage CreateEmail(Mailbox mailbox, uint uid, string subject, EmailBodyCipher cipher)
    {
        var email = new EmailMessage
        {
            Mailbox = mailbox,
            UidValidity = 1,
            ImapUid = uid,
            Sender = "sender@example.test",
            Subject = subject,
            ReceivedAt = DateTimeOffset.UtcNow,
            ClassificationStatus = EmailClassificationStatus.Classified,
        };
        email.TextBody = cipher.Encrypt(email.Id, "Email body");
        return email;
    }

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
