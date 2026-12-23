using System.Net;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Hintdesk.Siftly.Api.Tests.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Classification;

public sealed class ResyncProcessorTests
{
    [Fact]
    public async Task ResyncAllEnqueuesAnOwnerScopedBackgroundJob()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var otherUser = await factory.CreateUserAsync("other@example.test", "StrongPassword123!", "User");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id);
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", owner.Id);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");
        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/mailboxes/{mailboxId}/resync-all");
        request.Headers.Add("X-CSRF-TOKEN", token);

        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var jobId = body.RootElement.GetProperty("jobId").GetGuid();

        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);
        Assert.Equal(SyncJobType.ResyncAll, job.Type);
        Assert.Equal(SyncJobStatus.Queued, job.Status);
        Assert.Equal(owner.Id, job.RequestedByUserId);

        using var foreignClient = factory.CreateHttpsClient();
        foreignClient.DefaultRequestHeaders.Add("X-Test-User", otherUser.Id);
        foreignClient.DefaultRequestHeaders.Add("X-Test-Role", "User");
        var foreignToken = await factory.GetAntiforgeryTokenAsync(foreignClient);
        using var foreignRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/mailboxes/{mailboxId}/resync-all");
        foreignRequest.Headers.Add("X-CSRF-TOKEN", foreignToken);
        using var foreignResponse = await foreignClient.SendAsync(foreignRequest);
        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
    }

    [Fact]
    public async Task ResyncAllReturnsConflictWhenAnotherJobTypeIsActive()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = new SqlJobQueue(database);
        var activeJobId = await queue.EnqueueAsync(
            mailboxId,
            owner.Id,
            SyncJobType.Sync,
            CancellationToken.None);
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", owner.Id);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");
        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/mailboxes/{mailboxId}/resync-all");
        request.Headers.Add("X-CSRF-TOKEN", token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(activeJobId, body.RootElement.GetProperty("activeJobId").GetGuid());
        Assert.Single(await database.SyncJobs.ToListAsync());
    }

    [Fact]
    public async Task KeepsOldLabelsWhenJobFails()
    {
        var classificationCount = 0;
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(new TestImapMailboxClient());
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                (_, categories, _) =>
                {
                    classificationCount++;
                    return classificationCount == 1
                        ? Task.FromResult<IReadOnlyList<CategoryProbability>>(
                            [new CategoryProbability(categories[0].Id, 0.9, "new-model")])
                        : Task.FromException<IReadOnlyList<CategoryProbability>>(
                            new InvalidOperationException("Decision service unavailable."));
                }));
        });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var (mailboxId, emailIds, oldCategoryId) = await CreateMailboxWithEmailsAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId,
            owner.Id,
            SyncJobType.ResyncAll,
            CancellationToken.None);
        var job = await scope.ServiceProvider.GetRequiredService<IJobQueue>()
            .ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.NotNull(job);
        Assert.Equal(jobId, job.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
                .ProcessAsync(job, (_, _, _) => Task.CompletedTask, CancellationToken.None));

        database.ChangeTracker.Clear();
        var labels = await database.EmailLabels
            .AsNoTracking()
            .Where(label => emailIds.Contains(label.EmailMessageId))
            .ToArrayAsync();
        Assert.Equal(emailIds.Length, labels.Length);
        Assert.All(labels, label => Assert.Equal(oldCategoryId, label.CategoryId));
    }

    private static async Task<(Guid MailboxId, Guid[] EmailIds, Guid OldCategoryId)> CreateMailboxWithEmailsAsync(
        TestWebApplicationFactory factory,
        string ownerUserId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<MailboxSecretProtector>();
        var group = new CategoryGroup { OwnerUserId = ownerUserId, Name = "Support" };
        var category = new Category { Name = "Existing", CategoryGroup = group };
        var mailbox = new Mailbox
        {
            OwnerUserId = ownerUserId,
            Name = "Inbox",
            Host = "imap.example.test",
            Port = 993,
            Username = ownerUserId,
            EncryptedPassword = protector.Protect("app-secret"),
        };
        mailbox.GroupAssignments.Add(new MailboxGroupAssignment
        {
            Mailbox = mailbox,
            CategoryGroup = group,
        });
        var emails = new[]
        {
            new EmailMessage
            {
                Mailbox = mailbox,
                UidValidity = 1,
                ImapUid = 1,
                Sender = "one@example.test",
                Subject = "First",
                TextBody = "First message",
                ClassificationStatus = EmailClassificationStatus.Classified,
            },
            new EmailMessage
            {
                Mailbox = mailbox,
                UidValidity = 1,
                ImapUid = 2,
                Sender = "two@example.test",
                Subject = "Second",
                TextBody = "Second message",
                ClassificationStatus = EmailClassificationStatus.Classified,
            },
        };
        foreach (var email in emails)
        {
            email.Labels.Add(new EmailLabel
            {
                EmailMessage = email,
                Category = category,
                Probability = 0.9m,
                ModelName = "old-model",
            });
        }

        database.AddRange(group, category, mailbox);
        database.EmailMessages.AddRange(emails);
        await database.SaveChangesAsync();
        return (mailbox.Id, emails.Select(email => email.Id).ToArray(), category.Id);
    }
}
