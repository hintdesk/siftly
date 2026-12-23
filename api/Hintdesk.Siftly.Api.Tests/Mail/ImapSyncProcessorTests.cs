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
    public async Task InitialImportFetchesLatestTenMessages()
    {
        var fakeImap = new TestImapMailboxClient
        {
            LatestResult = new ImapFetchResult(
                7,
                Enumerable.Range(1, 12).Select(index => CreateEmail((uint)index, $"id-{index}")).ToArray()),
        };
        using var factory = CreateFactory(fakeImap);
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
        var jobId = await queue.EnqueueAsync(
            mailboxId,
            owner.Id,
            SyncJobType.InitialImport,
            CancellationToken.None);
        var job = await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, (_, _, _) => Task.CompletedTask, CancellationToken.None);

        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(10, fakeImap.LastLatestLimit);
        Assert.Equal(10, await database.EmailMessages.CountAsync(message => message.MailboxId == mailboxId));
        Assert.Equal(7, (await database.Mailboxes.FindAsync(mailboxId))!.LastUidValidity);
        Assert.Equal(12u, (await database.Mailboxes.FindAsync(mailboxId))!.LastSyncedUid);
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
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var mailboxId = await CreateMailboxAsync(factory, owner.Id, lastUidValidity: 11, lastSyncedUid: 15);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        database.EmailMessages.Add(new EmailMessage
        {
            MailboxId = mailboxId,
            UidValidity = 11,
            ImapUid = 1,
            MessageId = "same-message",
            Sender = "sender@example.test",
            Subject = "Existing",
            ReceivedAt = DateTimeOffset.UtcNow,
            TextBody = "Existing body",
        });
        await database.SaveChangesAsync();
        var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
        var jobId = await queue.EnqueueAsync(
            mailboxId,
            owner.Id,
            SyncJobType.Sync,
            CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, (_, _, _) => Task.CompletedTask, CancellationToken.None);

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
        string ownerUserId,
        long? lastUidValidity = null,
        uint? lastSyncedUid = null)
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
            LastUidValidity = lastUidValidity,
            LastSyncedUid = lastSyncedUid,
        };
        database.Mailboxes.Add(mailbox);
        await database.SaveChangesAsync();
        return mailbox.Id;
    }

    private static ImapEmail CreateEmail(uint uid, string messageId) =>
        new(
            uid,
            messageId,
            "sender@example.test",
            $"Subject {uid}",
            DateTimeOffset.UtcNow,
            $"Body {uid}");
}
