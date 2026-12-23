using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Mail;

public class EmailSyncProcessorTests
{
    [Fact]
    public async Task MissingFoundrySettingsAreReportedWithoutLosingImportedEmail()
    {
        var fakeImap = new TestImapMailboxClient
        {
            LatestResult = new ImapFetchResult(
                3,
                [new ImapEmail(8, "new-message", "sender@example.test", "New mail", DateTimeOffset.UtcNow, "Body")]),
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(fakeImap);
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                (_, _, _) => Task.FromException<IReadOnlyList<CategoryProbability>>(
                    new FoundryConfigurationMissingException())));
        });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, owner.Id, SyncJobType.InitialImport, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        var handler = scope.ServiceProvider.GetServices<ISyncJobHandler>()
            .Single(candidate => candidate.Type == SyncJobType.InitialImport);
        var error = await Assert.ThrowsAsync<EmailClassificationFailedException>(() =>
            handler.ExecuteAsync(job, (_, _, _) => Task.CompletedTask, CancellationToken.None));

        Assert.Contains("Foundry", error.Message);
        var email = await database.EmailMessages.SingleAsync(item => item.MailboxId == mailboxId);
        Assert.Equal(EmailClassificationStatus.Failed, email.ClassificationStatus);
        Assert.Contains("Foundry", email.ClassificationError);
    }

    [Fact]
    public async Task PersistsUnclassifiedEmailOnClassifierFailure()
    {
        var fakeImap = new TestImapMailboxClient
        {
            LatestResult = new ImapFetchResult(
                3,
                [new ImapEmail(8, "new-message", "sender@example.test", "New mail", DateTimeOffset.UtcNow, "Private body")]),
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(fakeImap);
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                (_, _, _) => Task.FromException<IReadOnlyList<CategoryProbability>>(
                    new InvalidOperationException("provider error includes private content"))));
        });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobQueue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
        var jobId = await jobQueue.EnqueueAsync(
            mailboxId,
            owner.Id,
            SyncJobType.InitialImport,
            CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        var result = await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, (_, _, _) => Task.CompletedTask, CancellationToken.None);

        database.ChangeTracker.Clear();
        var message = await database.EmailMessages
            .Include(item => item.Labels)
            .SingleAsync(item => item.MailboxId == mailboxId);
        Assert.Equal(1, result.ClassificationFailures);
        Assert.Equal(EmailClassificationStatus.Failed, message.ClassificationStatus);
        Assert.Equal("Classification failed.", message.ClassificationError);
        Assert.Empty(message.Labels);
    }

    private static async Task<Guid> CreateMailboxWithCategoryAsync(
        TestWebApplicationFactory factory,
        string ownerUserId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<MailboxSecretProtector>();
        var group = new CategoryGroup { OwnerUserId = ownerUserId, Name = "Operations" };
        var category = new Category { Name = "Urgent", CategoryGroup = group };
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
        database.AddRange(group, category, mailbox);
        await database.SaveChangesAsync();
        return mailbox.Id;
    }
}
