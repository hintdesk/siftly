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

public sealed class ResyncAllTests
{
    private static readonly DateOnly SyncFrom = new(2026, 1, 10);

    [Fact]
    public async Task ResyncAllReplacesEmailsAndLabelsWithServerContentSinceDate()
    {
        var imap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(1,
            [
                Message(1, SyncFrom.AddDays(-1)),
                Message(2, SyncFrom),
                Message(5, SyncFrom.AddDays(3)),
            ]),
        };
        using var factory = CreateFactory(imap, new RecordingBatchEmailClassifier());
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, oldEmailIds, oldCategoryId) = await CreateMailboxWithEmailsAsync(factory, owner.Id, 3);
        using var scope = factory.Services.CreateScope();
        var job = await EnqueueAsync(scope, mailboxId, "app-secret");

        await Handler(scope).ExecuteAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        database.ChangeTracker.Clear();
        var emails = await database.EmailMessages.AsNoTracking().Include(email => email.Labels).ToArrayAsync();
        Assert.Equal(SyncFrom, imap.LastSince);
        Assert.Equal([2u, 5u], emails.Select(email => email.ImapUid).Order().ToArray());
        Assert.DoesNotContain(emails, email => oldEmailIds.Contains(email.Id));
        Assert.All(emails, email =>
        {
            Assert.Equal(EmailClassificationStatus.Classified, email.ClassificationStatus);
            var label = Assert.Single(email.Labels);
            Assert.Equal(oldCategoryId, label.CategoryId);
            Assert.Equal("test-model", label.ModelName);
        });
        Assert.Equal(2, await database.EmailLabels.CountAsync());
    }

    [Fact]
    public async Task ResyncAllSucceedsAfterPasswordChange()
    {
        var imap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(1, [Message(7, SyncFrom.AddDays(1))]),
        };
        using var factory = CreateFactory(imap, new RecordingBatchEmailClassifier());
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id, 2, "old-password");
        using var scope = factory.Services.CreateScope();
        var job = await EnqueueAsync(scope, mailboxId, "new-password");

        await Handler(scope).ExecuteAsync(job, "new-password", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        database.ChangeTracker.Clear();
        var email = await database.EmailMessages.SingleAsync();
        var mailbox = await database.Mailboxes.SingleAsync(item => item.Id == mailboxId);
        using var cipher = new EmailBodyCipher(mailboxId, "new-password");
        Assert.Equal("Body 7", cipher.Decrypt(email.Id, email.TextBody));
        Assert.True(cipher.MatchesVerifier(mailbox.BodyKeyVerifier!));
    }

    [Fact]
    public async Task ResyncAllWithNoEmailsSinceDateEmptiesMailbox()
    {
        var imap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(1, [Message(1, SyncFrom.AddDays(-30))]),
        };
        using var factory = CreateFactory(imap, new RecordingBatchEmailClassifier());
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id, 2);
        using var scope = factory.Services.CreateScope();
        var job = await EnqueueAsync(scope, mailboxId, "app-secret");
        var progress = new List<(int Completed, int? Total)>();

        await Handler(scope).ExecuteAsync(job, "app-secret", (completed, total, _) =>
        {
            progress.Add((completed, total));
            return Task.CompletedTask;
        }, CancellationToken.None);

        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(0, await database.EmailMessages.CountAsync());
        Assert.Equal(0, await database.EmailLabels.CountAsync());
        Assert.Equal((0, (int?)0), progress[^1]);
    }

    [Fact]
    public async Task SyncAfterResyncAllUsesMaxImportedUid()
    {
        var imap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(9, [Message(40, SyncFrom), Message(41, SyncFrom.AddDays(1))]),
            NewResult = new ImapFetchResult(9, []),
        };
        using var factory = CreateFactory(imap, new RecordingBatchEmailClassifier());
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id, 1);
        using var scope = factory.Services.CreateScope();
        var job = await EnqueueAsync(scope, mailboxId, "app-secret");
        await Handler(scope).ExecuteAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);
        var queue = scope.ServiceProvider.GetRequiredService<IJobQueue>();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await database.SyncJobs.Where(item => item.Id == job.Id)
            .ExecuteUpdateAsync(updates => updates.SetProperty(item => item.Status, SyncJobStatus.Succeeded));
        var syncJobId = await queue.EnqueueAsync(mailboxId, "app-secret", SyncJobType.Sync, CancellationToken.None);
        var syncJob = await database.SyncJobs.SingleAsync(item => item.Id == syncJobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(syncJob, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(new MailboxCursor(9, 41), imap.LastCursor);
        Assert.Equal(2, await database.EmailMessages.CountAsync());
    }

    [Fact]
    public async Task ImportWithNoEmailsSinceDateStillSetsCursorToServerHighestUid()
    {
        var imap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(4, [Message(1, SyncFrom.AddDays(-5)), Message(3, SyncFrom.AddDays(-2))]),
            NewResult = new ImapFetchResult(4, []),
        };
        using var factory = CreateFactory(imap, new RecordingBatchEmailClassifier());
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id, 1);
        using var scope = factory.Services.CreateScope();
        var job = await EnqueueAsync(scope, mailboxId, "app-secret");
        await Handler(scope).ExecuteAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        await database.SyncJobs.Where(item => item.Id == job.Id)
            .ExecuteUpdateAsync(updates => updates.SetProperty(item => item.Status, SyncJobStatus.Succeeded));
        var syncJobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>()
            .EnqueueAsync(mailboxId, "app-secret", SyncJobType.Sync, CancellationToken.None);
        var syncJob = await database.SyncJobs.SingleAsync(item => item.Id == syncJobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(syncJob, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(new MailboxCursor(4, 3), imap.LastCursor);
    }

    [Fact]
    public async Task ResyncAllClassificationFailureKeepsEmailsAsFailedAndFailsJob()
    {
        var imap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(1, [Message(1, SyncFrom), Message(2, SyncFrom)]),
        };
        using var factory = CreateFactory(imap, new TestEmailClassifier((_, _, _) =>
            Task.FromException<IReadOnlyList<CategoryProbability>>(new InvalidOperationException("Down."))));
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id, 3);
        using var scope = factory.Services.CreateScope();
        var job = await EnqueueAsync(scope, mailboxId, "app-secret");

        await Assert.ThrowsAsync<EmailClassificationFailedException>(() =>
            Handler(scope).ExecuteAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None));

        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        database.ChangeTracker.Clear();
        var emails = await database.EmailMessages.AsNoTracking().ToArrayAsync();
        Assert.Equal(2, emails.Length);
        Assert.All(emails, email => Assert.Equal(EmailClassificationStatus.Failed, email.ClassificationStatus));
        Assert.Equal(0, await database.EmailLabels.CountAsync());
    }

    [Fact]
    public async Task ResyncAllClassifiesInBatchesOfOneHundred()
    {
        var classifier = new RecordingBatchEmailClassifier();
        var imap = new TestImapMailboxClient
        {
            SinceResult = new ImapFetchResult(1,
                Enumerable.Range(1, 250).Select(index => Message((uint)index, SyncFrom)).ToArray()),
        };
        using var factory = CreateFactory(imap, classifier);
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id, 1);
        using var scope = factory.Services.CreateScope();
        var job = await EnqueueAsync(scope, mailboxId, "app-secret");

        await Handler(scope).ExecuteAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal([100, 100, 50], imap.SinceBatchSizes);
        Assert.Equal([100, 100, 50], classifier.BatchSizes);
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(250, await database.EmailMessages.CountAsync());
    }

    [Fact]
    public async Task ResyncAllEnqueuesAnOwnerScopedBackgroundJob()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var otherUser = await factory.CreateMailboxAsync("other@example.test");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id);
        using var client = factory.CreateHttpsClient();
        factory.Authorize(client, owner.Id);
        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/mailboxes/{mailboxId}/resync-all") { Content = System.Net.Http.Json.JsonContent.Create(new { password = "app-secret" }) };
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
        Assert.Equal(mailboxId, job.MailboxId);

        using var foreignClient = factory.CreateHttpsClient();
        factory.Authorize(foreignClient, otherUser.Id);
        var foreignToken = await factory.GetAntiforgeryTokenAsync(foreignClient);
        using var foreignRequest = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/mailboxes/{mailboxId}/resync-all") { Content = System.Net.Http.Json.JsonContent.Create(new { password = "app-secret" }) };
        foreignRequest.Headers.Add("X-CSRF-TOKEN", foreignToken);
        using var foreignResponse = await foreignClient.SendAsync(foreignRequest);
        Assert.Equal(HttpStatusCode.NotFound, foreignResponse.StatusCode);
    }

    [Fact]
    public async Task ResyncAllReturnsConflictWhenAnotherJobTypeIsActive()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var queue = new SqlJobQueue(database, scope.ServiceProvider.GetRequiredService<TransientJobCredentials>());
        var activeJobId = await queue.EnqueueAsync(mailboxId, "app-secret", SyncJobType.Sync, CancellationToken.None);
        using var client = factory.CreateHttpsClient();
        factory.Authorize(client, owner.Id);
        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            $"/api/mailboxes/{mailboxId}/resync-all") { Content = System.Net.Http.Json.JsonContent.Create(new { password = "app-secret" }) };
        request.Headers.Add("X-CSRF-TOKEN", token);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(activeJobId, body.RootElement.GetProperty("activeJobId").GetGuid());
        Assert.Single(await database.SyncJobs.ToListAsync());
    }

    private static ImapEmail Message(uint uid, DateOnly received) =>
        new(uid, $"message-{uid}", "sender@example.test", $"Subject {uid}",
            new DateTimeOffset(received.ToDateTime(new TimeOnly(12, 0)), TimeSpan.Zero), $"Body {uid}");

    private static TestWebApplicationFactory CreateFactory(TestImapMailboxClient imap, IEmailClassifier classifier) =>
        new(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton(classifier);
        });

    private static ISyncJobHandler Handler(IServiceScope scope) =>
        scope.ServiceProvider.GetServices<ISyncJobHandler>().Single(handler => handler.Type == SyncJobType.ResyncAll);

    private static async Task<SyncJob> EnqueueAsync(IServiceScope scope, Guid mailboxId, string password)
    {
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, password, SyncJobType.ResyncAll, CancellationToken.None);
        return await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>()
            .SyncJobs.SingleAsync(item => item.Id == jobId);
    }

    private static async Task<(Guid MailboxId, Guid[] EmailIds, Guid CategoryId)> CreateMailboxWithEmailsAsync(
        TestWebApplicationFactory factory,
        Guid mailboxId,
        int emailCount = 2,
        string password = "app-secret")
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var group = new CategoryGroup { MailboxId = mailboxId, Name = "Support" };
        var category = new Category { Name = "Existing", CategoryGroup = group };
        var mailbox = await database.Mailboxes.SingleAsync(item => item.Id == mailboxId);
        mailbox.SyncFromDate = SyncFrom;
        mailbox.GroupAssignments.Add(new MailboxGroupAssignment { Mailbox = mailbox, CategoryGroup = group });
        var emails = Enumerable.Range(1, emailCount)
            .Select(index => new EmailMessage
            {
                Mailbox = mailbox,
                UidValidity = 1,
                ImapUid = (uint)(1000 + index),
                Sender = $"sender-{index}@example.test",
                Subject = $"Old {index}",
                ClassificationStatus = EmailClassificationStatus.Classified,
            })
            .ToArray();
        using var cipher = new EmailBodyCipher(mailboxId, password);
        mailbox.BodyKeyVerifier = cipher.CreateVerifier();
        foreach (var email in emails)
        {
            email.TextBody = cipher.Encrypt(email.Id, "Old body");
            email.Labels.Add(new EmailLabel
            {
                EmailMessage = email,
                Category = category,
                Probability = 0.9m,
                ModelName = "old-model",
            });
        }

        database.AddRange(group, category);
        database.EmailMessages.AddRange(emails);
        await database.SaveChangesAsync();
        return (mailbox.Id, emails.Select(email => email.Id).ToArray(), category.Id);
    }

    private sealed class RecordingBatchEmailClassifier : IEmailClassifier
    {
        public List<int> BatchSizes { get; } = [];

        public Task<IReadOnlyDictionary<Guid, IReadOnlyList<CategoryProbability>>> ClassifyBatchAsync(
            IReadOnlyList<EmailMessage> emails,
            IReadOnlyList<Category> categories,
            CancellationToken cancellationToken)
        {
            BatchSizes.Add(emails.Count);
            return Task.FromResult<IReadOnlyDictionary<Guid, IReadOnlyList<CategoryProbability>>>(
                emails.ToDictionary(
                    email => email.Id,
                    _ => (IReadOnlyList<CategoryProbability>)categories
                        .Select(category => new CategoryProbability(category.Id, 0.9, "test-model"))
                        .ToArray()));
        }

        public Task<IReadOnlyList<CategoryProbability>> ClassifyAsync(
            EmailMessage email,
            IReadOnlyList<Category> categories,
            CancellationToken cancellationToken) =>
            throw new InvalidOperationException("Resync must use batch classification.");
    }
}
