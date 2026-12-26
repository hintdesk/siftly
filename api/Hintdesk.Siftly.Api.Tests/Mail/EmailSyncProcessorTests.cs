using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace Hintdesk.Siftly.Api.Tests.Mail;

public class EmailSyncProcessorTests
{
    [Fact]
    public async Task SyncPersistsImportedEmailsInBatches()
    {
        await using var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var counter = new SaveChangesCounter();
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite(connection).AddInterceptors(counter).Options;
        await using var database = new ApplicationDbContext(options);
        await database.Database.EnsureCreatedAsync();
        var mailbox = new Mailbox { Name = "Mailbox", Host = "imap.example.test", Username = "user" };
        var job = new SyncJob { Mailbox = mailbox, Type = SyncJobType.Sync };
        database.AddRange(mailbox, job);
        await database.SaveChangesAsync();
        counter.Count = 0;
        var imap = new TestImapMailboxClient
        {
            NewResult = new ImapFetchResult(1, Enumerable.Range(1, 250).Select(index =>
                new ImapEmail((uint)index, $"message-{index}", "sender@example.test", "Subject",
                    DateTimeOffset.UtcNow, $"Body {index}")).ToArray()),
        };
        var processor = new EmailSyncProcessor(database, imap,
            new TestEmailClassifier((_, _, _) => Task.FromResult<IReadOnlyList<CategoryProbability>>([])),
            NullLogger<EmailSyncProcessor>.Instance);

        await processor.ProcessAsync(job, "secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(250, await database.EmailMessages.CountAsync());
        Assert.InRange(counter.Count, 1, 5);
    }

    [Fact]
    public async Task SyncWithChangedPasswordKeepsExistingBodiesAndRequestsResync()
    {
        var imap = new TestImapMailboxClient
        {
            NewResult = new ImapFetchResult(1,
                [new ImapEmail(2, "new", "sender@example.test", "Subject", DateTimeOffset.UtcNow, "New body")]),
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                (_, _, _) => Task.FromResult<IReadOnlyList<CategoryProbability>>([])));
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var trackedMailbox = await database.Mailboxes.SingleAsync(item => item.Id == mailbox.Id);
        var existing = new EmailMessage { MailboxId = mailbox.Id, UidValidity = 1, ImapUid = 1 };
        using (var cipher = new EmailBodyCipher(mailbox.Id, "old-password"))
        {
            trackedMailbox.BodyKeyVerifier = cipher.CreateVerifier();
            existing.TextBody = cipher.Encrypt(existing.Id, "Existing body");
        }
        database.EmailMessages.Add(existing);
        await database.SaveChangesAsync();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "new-password", SyncJobType.Sync, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        var error = await Assert.ThrowsAsync<MailboxBodyPasswordException>(() =>
            scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
                .ProcessAsync(job, "new-password", (_, _, _) => Task.CompletedTask, CancellationToken.None));

        Assert.Contains("Resync-all", error.Message);
        database.ChangeTracker.Clear();
        Assert.Single(await database.EmailMessages.ToArrayAsync());
        using var oldCipher = new EmailBodyCipher(mailbox.Id, "old-password");
        var saved = await database.EmailMessages.SingleAsync();
        Assert.Equal("Existing body", oldCipher.Decrypt(saved.Id, saved.TextBody));
    }

    [Fact]
    public async Task InitialImportDoesNotPersistPlaintextEmailBody()
    {
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(new TestImapMailboxClient
            {
                SinceResult = new ImapFetchResult(3,
                    [new ImapEmail(1, "message-1", "sender@example.test", "Subject",
                        DateTimeOffset.UtcNow, "Private body")]),
            });
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                (_, _, _) => Task.FromResult<IReadOnlyList<CategoryProbability>>([])));
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "app-secret", SyncJobType.InitialImport, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        database.ChangeTracker.Clear();
        var email = await database.EmailMessages.SingleAsync();
        Assert.DoesNotContain("Private body", email.TextBody);
        using var cipher = new EmailBodyCipher(mailbox.Id, "app-secret");
        Assert.Equal("Private body", cipher.Decrypt(email.Id, email.TextBody));
    }

    [Fact]
    public async Task SyncClassifiesStoredEncryptedBody()
    {
        string? classifiedBody = null;
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(new TestImapMailboxClient
            {
                NewResult = new ImapFetchResult(3,
                    [new ImapEmail(1, "message-1", "sender@example.test", "Subject",
                        DateTimeOffset.UtcNow, "Private body")]),
            });
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier((email, _, _) =>
            {
                classifiedBody = email.TextBody;
                return Task.FromResult<IReadOnlyList<CategoryProbability>>([]);
            }));
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        await CreateMailboxWithCategoryAsync(factory, mailbox.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var existing = new EmailMessage
        {
            MailboxId = mailbox.Id, UidValidity = 3, ImapUid = 1, MessageId = "message-1",
            Sender = "sender@example.test", Subject = "Subject",
        };
        using (var cipher = new EmailBodyCipher(mailbox.Id, "app-secret"))
        {
            existing.TextBody = cipher.Encrypt(existing.Id, "Private body");
        }
        database.EmailMessages.Add(existing);
        await database.SaveChangesAsync();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "app-secret", SyncJobType.Sync, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        database.ChangeTracker.Clear();
        var email = await database.EmailMessages.SingleAsync();
        Assert.DoesNotContain("Private body", email.TextBody);
        Assert.Equal("Private body", classifiedBody);
    }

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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, "app-secret", SyncJobType.Sync, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var existing = new EmailMessage
        {
            MailboxId = mailboxId,
            UidValidity = 3,
            ImapUid = 1,
            MessageId = "existing-message",
            Sender = "sender@example.test",
            Subject = "Existing",
            ReceivedAt = receivedAt,
            ClassificationStatus = EmailClassificationStatus.Unclassified,
        };
        using (var cipher = new EmailBodyCipher(mailboxId, "app-secret"))
        {
            existing.TextBody = cipher.Encrypt(existing.Id, "Body");
        }
        database.EmailMessages.Add(existing);
        await database.SaveChangesAsync();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, "app-secret", SyncJobType.Sync, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, "app-secret", SyncJobType.Sync, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(
                job,
                "app-secret",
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
    public async Task SyncReportsCompleteWhenMessagesShareAnId()
    {
        var fakeImap = new TestImapMailboxClient
        {
            NewResult = new ImapFetchResult(3, Enumerable.Range(1, 2).Select(index =>
                new ImapEmail((uint)index, "same-id", "sender@example.test", "Subject",
                    DateTimeOffset.UtcNow, "Body")).ToArray()),
        };
        var classifier = new RecordingBatchEmailClassifier();
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(fakeImap);
            services.AddSingleton<IEmailClassifier>(classifier);
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        await CreateMailboxWithCategoryAsync(factory, mailbox.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "secret", SyncJobType.Sync, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);
        var progress = new List<int>();

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>().ProcessAsync(
            job, "secret", (count, _, _) => { progress.Add(count); return Task.CompletedTask; }, CancellationToken.None);

        Assert.Equal(2, progress[^1]);
        Assert.Single(await database.EmailMessages.ToArrayAsync());
        Assert.Equal([1], classifier.BatchSizes);
    }

    [Fact]
    public async Task NormalizesImapMessageDateToUtcBeforePersistence()
    {
        var receivedAt = new DateTimeOffset(2026, 1, 2, 14, 30, 0, TimeSpan.FromHours(1));
        var fakeImap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(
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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, "app-secret", SyncJobType.InitialImport, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        var email = await database.EmailMessages.SingleAsync(item => item.MailboxId == mailboxId);
        Assert.Equal(TimeSpan.Zero, email.ReceivedAt.Offset);
        Assert.Equal(receivedAt.ToUniversalTime(), email.ReceivedAt);
    }

    [Fact]
    public async Task MissingFoundrySettingsAreReportedWithoutLosingImportedEmail()
    {
        var fakeImap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(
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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, "app-secret", SyncJobType.InitialImport, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        var handler = scope.ServiceProvider.GetServices<ISyncJobHandler>()
            .Single(candidate => candidate.Type == SyncJobType.InitialImport);
        var error = await Assert.ThrowsAsync<EmailClassificationFailedException>(() =>
            handler.ExecuteAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None));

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
            SinceResult = new ImapFetchResult(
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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = await CreateMailboxWithCategoryAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobQueue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
        var jobId = await jobQueue.EnqueueAsync(
            mailboxId,
            "app-secret",
            SyncJobType.InitialImport,
            CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        var result = await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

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
        Guid mailboxId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var group = new CategoryGroup { MailboxId = mailboxId, Name = "Operations" };
        var category = new Category { Name = "Urgent", CategoryGroup = group };
        var mailbox = await database.Mailboxes.SingleAsync(item => item.Id == mailboxId);
        mailbox.GroupAssignments.Add(new MailboxGroupAssignment
        {
            Mailbox = mailbox,
            CategoryGroup = group,
        });
        database.AddRange(group, category);
        await database.SaveChangesAsync();
        return mailbox.Id;
    }

    private static async Task<Guid> CreateMailboxAsync(
        TestWebApplicationFactory factory,
        Guid mailboxId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var mailbox = await database.Mailboxes.SingleAsync(item => item.Id == mailboxId);
        mailbox.SyncFromDate = new DateOnly(2026, 1, 1);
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

    private sealed class SaveChangesCounter : SaveChangesInterceptor
    {
        public int Count { get; set; }

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            Count++;
            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
