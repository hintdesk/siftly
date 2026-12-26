using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Mail;

public class ImapSyncProcessorTests
{
    [Fact]
    public async Task InitialImportImportsAllEmailsSinceSyncFromDate()
    {
        var since = new DateOnly(2026, 2, 1);
        var older = Enumerable.Range(1, 3).Select(index =>
            CreateEmail((uint)index, $"old-{index}", since.AddDays(-1)));
        var recent = Enumerable.Range(4, 250).Select(index =>
            CreateEmail((uint)index, $"id-{index}", since));
        var fakeImap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(7, older.Concat(recent).ToArray()),
        };
        using var factory = CreateFactory(fakeImap);
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id, syncFromDate: since);
        using var scope = factory.Services.CreateScope();
        var job = await EnqueueAsync(scope, mailboxId, SyncJobType.InitialImport);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(since, fakeImap.LastSince);
        Assert.Equal([100, 100, 50], fakeImap.SinceBatchSizes);
        Assert.Equal(250, await database.EmailMessages.CountAsync(message => message.MailboxId == mailboxId));
        Assert.Equal(7, (await database.Mailboxes.FindAsync(mailboxId))!.LastUidValidity);
        Assert.Equal(253u, (await database.Mailboxes.FindAsync(mailboxId))!.LastSyncedUid);
    }

    [Fact]
    public async Task InitialImportStoresAndClassifiesEachBatchBeforeNext()
    {
        var since = new DateOnly(2026, 2, 1);
        var observations = new List<(int Stored, int Labelled)>();
        TestWebApplicationFactory? factoryReference = null;
        var fakeImap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(1,
                Enumerable.Range(1, 150).Select(index => CreateEmail((uint)index, $"id-{index}", since)).ToArray()),
        };
        fakeImap.BeforeSinceBatch = async _ =>
        {
            using var probe = factoryReference!.Services.CreateScope();
            var probeDatabase = probe.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            observations.Add((await probeDatabase.EmailMessages.CountAsync(), await probeDatabase.EmailLabels.CountAsync()));
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(fakeImap);
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier((_, categories, _) =>
                Task.FromResult<IReadOnlyList<CategoryProbability>>(
                    [new CategoryProbability(categories[0].Id, 0.9, "test-model")])));
        });
        factoryReference = factory;
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id, syncFromDate: since, withCategory: true);
        using var scope = factory.Services.CreateScope();
        var job = await EnqueueAsync(scope, mailboxId, SyncJobType.InitialImport);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal([(0, 0), (100, 100)], observations);
    }

    private static async Task<SyncJob> EnqueueAsync(IServiceScope scope, Guid mailboxId, SyncJobType type)
    {
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>()
            .EnqueueAsync(mailboxId, "app-secret", type, CancellationToken.None);
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .SyncJobs.SingleAsync(item => item.Id == jobId);
    }

    [Fact]
    public async Task DeduplicatesUidAndHandlesUidValidityChange()
    {
        var fakeImap = new TestImapMailboxClient
        {
            NewResult = new ImapFetchResult(
                22,
                [
                    CreateEmail(1, "same-message"),
                    CreateEmail(2, "new-message"),
                ]),
        };
        using var factory = CreateFactory(fakeImap);
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id, lastUidValidity: 11, lastSyncedUid: 15);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var existing = new EmailMessage
        {
            MailboxId = mailboxId,
            UidValidity = 11,
            ImapUid = 1,
            MessageId = "same-message",
            Sender = "sender@example.test",
            Subject = "Existing",
            ReceivedAt = DateTimeOffset.UtcNow,
        };
        using (var cipher = new EmailBodyCipher(mailboxId, "app-secret"))
        {
            existing.TextBody = cipher.Encrypt(existing.Id, "Existing body");
        }
        database.EmailMessages.Add(existing);
        await database.SaveChangesAsync();
        var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
        var jobId = await queue.EnqueueAsync(
            mailboxId,
            "app-secret",
            SyncJobType.Sync,
            CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        database.ChangeTracker.Clear();
        var mailbox = await database.Mailboxes.AsNoTracking().SingleAsync(item => item.Id == mailboxId);
        var messages = await database.EmailMessages
            .AsNoTracking()
            .Where(message => message.MailboxId == mailboxId)
            .ToListAsync();
        Assert.Equal(new MailboxCursor(11, 15), fakeImap.LastCursor);
        Assert.Equal(22, mailbox.LastUidValidity);
        Assert.Equal(2u, mailbox.LastSyncedUid);
        Assert.Equal(2, messages.Count);
        Assert.Contains(messages, message => message.UidValidity == 11 && message.MessageId == "same-message");
        Assert.Contains(messages, message => message.UidValidity == 22 && message.MessageId == "new-message");
    }

    private static TestWebApplicationFactory CreateFactory(TestImapMailboxClient imap) =>
        new(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                (_, _, _) => Task.FromResult<IReadOnlyList<CategoryProbability>>([])));
        });

    private static async Task<Guid> CreateMailboxAsync(
        TestWebApplicationFactory factory,
        Guid mailboxId,
        long? lastUidValidity = null,
        uint? lastSyncedUid = null,
        DateOnly? syncFromDate = null,
        bool withCategory = false)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var mailbox = await database.Mailboxes.SingleAsync(item => item.Id == mailboxId);
        mailbox.LastUidValidity = lastUidValidity;
        mailbox.LastSyncedUid = lastSyncedUid;
        mailbox.SyncFromDate = syncFromDate ?? mailbox.SyncFromDate;
        if (withCategory)
        {
            var group = new CategoryGroup { MailboxId = mailboxId, Name = "Support" };
            database.AddRange(group, new Category { Name = "Existing", CategoryGroup = group });
            mailbox.GroupAssignments.Add(new MailboxGroupAssignment { Mailbox = mailbox, CategoryGroup = group });
        }
        await database.SaveChangesAsync();
        return mailbox.Id;
    }

    private static ImapEmail CreateEmail(uint uid, string messageId, DateOnly? received = null) =>
        new(
            uid,
            messageId,
            "sender@example.test",
            $"Subject {uid}",
            received is { } date
                ? new DateTimeOffset(date.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero)
                : DateTimeOffset.UtcNow,
            $"Body {uid}");
}
