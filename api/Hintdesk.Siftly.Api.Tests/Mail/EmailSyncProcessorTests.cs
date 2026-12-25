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
    public async Task SyncClassifiesEmailsInBatchesOfOneHundred()
    {
        var messages = Enumerable.Range(1, 250)
            .Select(index => new ImapEmail(
                (uint)index,
                $"message-{index}",
                "sender@example.test",
                $"Subject {index}",
                DateTimeOffset.UtcNow,
                $"Body {index}"))
            .ToArray();
        var fakeImap = new TestImapMailboxClient
        {
            NewResult = new ImapFetchResult(3, messages),
        };
        var classifier = new RecordingBatchEmailClassifier();
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(fakeImap);
            services.AddSingleton<IEmailClassifier>(classifier);
        });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, owner.Id, SyncJobType.Sync, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal([100, 100, 50], classifier.BatchSizes);
        Assert.Equal(250, await database.EmailMessages.CountAsync());
    }

    [Fact]
    public async Task SyncRetriesExistingUnclassifiedEmail()
    {
        var receivedAt = DateTimeOffset.UtcNow;
        var fakeImap = new TestImapMailboxClient
        {
            NewResult = new ImapFetchResult(
                3,
                [new ImapEmail(1, "existing-message", "sender@example.test", "Existing", receivedAt, "Body")]),
        };
        var classifier = new RecordingBatchEmailClassifier();
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(fakeImap);
            services.AddSingleton<IEmailClassifier>(classifier);
        });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        database.EmailMessages.Add(new EmailMessage
        {
            MailboxId = mailboxId,
            UidValidity = 3,
            ImapUid = 1,
            MessageId = "existing-message",
            Sender = "sender@example.test",
            Subject = "Existing",
            ReceivedAt = receivedAt,
            TextBody = "Body",
            ClassificationStatus = EmailClassificationStatus.Unclassified,
        });
        await database.SaveChangesAsync();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, owner.Id, SyncJobType.Sync, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal([1], classifier.BatchSizes);
        var email = await database.EmailMessages.SingleAsync();
        Assert.Equal(EmailClassificationStatus.Classified, email.ClassificationStatus);
    }

    [Fact]
    public async Task SyncDoesNotReportClassificationCompleteBeforeBatchFinishes()
    {
        var messages = Enumerable.Range(1, 2)
            .Select(index => new ImapEmail(
                (uint)index,
                $"message-{index}",
                "sender@example.test",
                $"Subject {index}",
                DateTimeOffset.UtcNow,
                $"Body {index}"))
            .ToArray();
        var progress = new List<int>();
        var progressAtBatchStart = Array.Empty<int>();
        var classifier = new RecordingBatchEmailClassifier(() =>
            progressAtBatchStart = progress.ToArray());
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(
                new TestImapMailboxClient { NewResult = new ImapFetchResult(3, messages) });
            services.AddSingleton<IEmailClassifier>(classifier);
        });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, owner.Id, SyncJobType.Sync, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(
                job,
                (completed, _, _) =>
                {
                    progress.Add(completed);
                    return Task.CompletedTask;
                },
                CancellationToken.None);

        Assert.Equal([0], progressAtBatchStart);
        Assert.Equal(2, progress[^1]);
    }

    [Fact]
    public async Task NormalizesImapMessageDateToUtcBeforePersistence()
    {
        var receivedAt = new DateTimeOffset(2026, 1, 2, 14, 30, 0, TimeSpan.FromHours(1));
        var fakeImap = new TestImapMailboxClient
        {
            LatestResult = new ImapFetchResult(
                3,
                [new ImapEmail(8, "offset-message", "sender@example.test", "Mail", receivedAt, "Body")]),
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(fakeImap);
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                (_, _, _) => Task.FromResult<IReadOnlyList<CategoryProbability>>([])));
        });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, owner.Id, SyncJobType.InitialImport, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, (_, _, _) => Task.CompletedTask, CancellationToken.None);

        var email = await database.EmailMessages.SingleAsync(item => item.MailboxId == mailboxId);
        Assert.Equal(TimeSpan.Zero, email.ReceivedAt.Offset);
        Assert.Equal(receivedAt.ToUniversalTime(), email.ReceivedAt);
    }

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

    private static async Task<Guid> CreateMailboxAsync(
        TestWebApplicationFactory factory,
        string ownerUserId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<MailboxSecretProtector>();
        var mailbox = new Mailbox
        {
            OwnerUserId = ownerUserId,
            Name = "Inbox",
            Host = "imap.example.test",
            Port = 993,
            Username = ownerUserId,
            EncryptedPassword = protector.Protect("app-secret"),
        };
        database.Add(mailbox);
        await database.SaveChangesAsync();
        return mailbox.Id;
    }

    private sealed class RecordingBatchEmailClassifier(Action? onBatch = null) : IEmailClassifier
    {
        public List<int> BatchSizes { get; } = [];

        public Task<IReadOnlyDictionary<Guid, IReadOnlyList<CategoryProbability>>> ClassifyBatchAsync(
            IReadOnlyList<EmailMessage> emails,
            IReadOnlyList<Category> categories,
            CancellationToken cancellationToken)
        {
            BatchSizes.Add(emails.Count);
            onBatch?.Invoke();
            return Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyList<CategoryProbability>>>(
                emails.ToDictionary(
                    email => email.Id,
                    _ => (IReadOnlyList<CategoryProbability>)categories
                        .Select(category => new CategoryProbability(category.Id, 0, "test-model"))
                        .ToArray()));
        }

        public Task<IReadOnlyList<CategoryProbability>> ClassifyAsync(
            EmailMessage email,
            IReadOnlyList<Category> categories,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Sync must use batch classification.");
    }
}
