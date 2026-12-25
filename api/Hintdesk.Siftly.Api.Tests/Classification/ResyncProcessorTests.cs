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
    public async Task ChangedPasswordReloadsBodiesInBatchesAndDeletesMissingEmails()
    {
        var classifiedBodies = new List<string>();
        var imap = new TestImapMailboxClient
        {
            AllResult = new ImapFetchResult(1, Enumerable.Range(1, 200)
                .Select(index => new ImapEmail((uint)index, null, "sender@example.test", $"Subject {index}",
                    DateTimeOffset.UtcNow, $"New body {index}")).ToArray()),
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier((email, categories, _) =>
            {
                classifiedBodies.Add(email.TextBody);
                return Task.FromResult<IReadOnlyList<CategoryProbability>>(
                    categories.Select(category => new CategoryProbability(category.Id, 0, "test-model")).ToArray());
            }));
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        var (_, emailIds, _) = await CreateMailboxWithEmailsAsync(factory, mailbox.Id, 201, "old-password");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "new-password", SyncJobType.ResyncAll, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
            .ProcessAsync(job, "new-password", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        database.ChangeTracker.Clear();
        var stored = await database.EmailMessages.AsNoTracking().ToArrayAsync();
        Assert.Equal([100, 100], imap.AllBatchSizes);
        Assert.Equal(200, stored.Length);
        Assert.DoesNotContain(stored, email => email.Id == emailIds[200]);
        Assert.Contains("New body 1", classifiedBodies);
        using var newCipher = new EmailBodyCipher(mailbox.Id, "new-password");
        Assert.All(stored, email =>
        {
            Assert.Equal($"New body {email.ImapUid}", newCipher.Decrypt(email.Id, email.TextBody));
        });
    }

    [Fact]
    public async Task FailedReloadPreservesExistingEmailsAndLabels()
    {
        var imap = new TestImapMailboxClient
        {
            AllResult = new ImapFetchResult(1, Enumerable.Range(1, 101)
                .Select(index => new ImapEmail((uint)index, null, "sender@example.test", $"Subject {index}",
                    DateTimeOffset.UtcNow, $"New body {index}")).ToArray()),
            FailAllAfterBatches = 1,
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton<IEmailClassifier>(new RecordingBatchEmailClassifier());
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        var (_, emailIds, _) = await CreateMailboxWithEmailsAsync(factory, mailbox.Id, 102, "old-password");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "new-password", SyncJobType.ResyncAll, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
                .ProcessAsync(job, "new-password", (_, _, _) => Task.CompletedTask, CancellationToken.None));

        database.ChangeTracker.Clear();
        var stored = await database.EmailMessages.AsNoTracking().ToArrayAsync();
        Assert.Equal(emailIds.Length, stored.Length);
        Assert.Equal(emailIds.Length, await database.EmailLabels.CountAsync());
        using var oldCipher = new EmailBodyCipher(mailbox.Id, "old-password");
        Assert.All(stored, email => Assert.Equal($"Body {email.ImapUid}", oldCipher.Decrypt(email.Id, email.TextBody)));
    }

    [Fact]
    public async Task CorruptEmailDoesNotTriggerDeletionWhenPasswordHasNotChanged()
    {
        var imap = new TestImapMailboxClient { AllResult = new ImapFetchResult(1, []) };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton<IEmailClassifier>(new RecordingBatchEmailClassifier());
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        var (_, emailIds, _) = await CreateMailboxWithEmailsAsync(factory, mailbox.Id, password: "password");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var corrupted = await database.EmailMessages.SingleAsync(email => email.Id == emailIds[0]);
        corrupted.TextBody = "not valid encrypted data";
        await database.SaveChangesAsync();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "password", SyncJobType.ResyncAll, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() =>
            scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
                .ProcessAsync(job, "password", (_, _, _) => Task.CompletedTask, CancellationToken.None));

        Assert.Equal(emailIds.Length, await database.EmailMessages.CountAsync());
        Assert.Empty(imap.AllBatchSizes);
    }

    [Fact]
    public async Task CorruptVerifierDoesNotDeleteEmailsDecryptableWithCurrentPassword()
    {
        var imap = new TestImapMailboxClient { AllResult = new ImapFetchResult(1, []) };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton<IEmailClassifier>(new RecordingBatchEmailClassifier());
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        var (_, emailIds, _) = await CreateMailboxWithEmailsAsync(factory, mailbox.Id, password: "password");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        (await database.Mailboxes.SingleAsync(item => item.Id == mailbox.Id)).BodyKeyVerifier = "corrupted";
        await database.SaveChangesAsync();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "password", SyncJobType.ResyncAll, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await Assert.ThrowsAnyAsync<System.Security.Cryptography.CryptographicException>(() =>
            scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
                .ProcessAsync(job, "password", (_, _, _) => Task.CompletedTask, CancellationToken.None));

        Assert.Equal(emailIds.Length, await database.EmailMessages.CountAsync());
        Assert.Equal(emailIds.Length, await database.EmailLabels.CountAsync());
    }

    [Fact]
    public async Task ChangedUidValidityWithoutMessageIdDoesNotDeleteAmbiguousEmails()
    {
        var imap = new TestImapMailboxClient
        {
            AllResult = new ImapFetchResult(2,
                [new ImapEmail(100, null, "sender@example.test", "Other", DateTimeOffset.UtcNow, "Other body")]),
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton<IEmailClassifier>(new RecordingBatchEmailClassifier());
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        var (_, emailIds, _) = await CreateMailboxWithEmailsAsync(factory, mailbox.Id, password: "old-password");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "new-password", SyncJobType.ResyncAll, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
                .ProcessAsync(job, "new-password", (_, _, _) => Task.CompletedTask, CancellationToken.None));

        Assert.Equal(emailIds.Length, await database.EmailMessages.CountAsync());
        Assert.Equal(emailIds.Length, await database.EmailLabels.CountAsync());
    }

    [Fact]
    public async Task ClassificationFailureAfterReloadPreservesOldBodiesAndLabels()
    {
        var imap = new TestImapMailboxClient
        {
            AllResult = new ImapFetchResult(1,
                [new ImapEmail(1, null, "sender@example.test", "Subject", DateTimeOffset.UtcNow, "Reloaded body")]),
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier((_, _, _) =>
                Task.FromException<IReadOnlyList<CategoryProbability>>(new InvalidOperationException("Classification failed."))));
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        var (_, emailIds, _) = await CreateMailboxWithEmailsAsync(factory, mailbox.Id, password: "old-password");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "new-password", SyncJobType.ResyncAll, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
                .ProcessAsync(job, "new-password", (_, _, _) => Task.CompletedTask, CancellationToken.None));

        database.ChangeTracker.Clear();
        var emails = await database.EmailMessages.AsNoTracking().ToArrayAsync();
        Assert.Equal(emailIds.Length, emails.Length);
        Assert.Equal(emailIds.Length, await database.EmailLabels.CountAsync());
        using var oldCipher = new EmailBodyCipher(mailbox.Id, "old-password");
        Assert.True(oldCipher.MatchesVerifier(
            (await database.Mailboxes.AsNoTracking().SingleAsync(item => item.Id == mailbox.Id)).BodyKeyVerifier!));
        Assert.All(emails, email => Assert.Equal($"Body {email.ImapUid}", oldCipher.Decrypt(email.Id, email.TextBody)));
    }

    [Fact]
    public async Task ChangedPasswordWithEmptyServerRemovesOldEmails()
    {
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(new TestImapMailboxClient { AllResult = new ImapFetchResult(1, []) });
            services.AddSingleton<IEmailClassifier>(new RecordingBatchEmailClassifier());
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("owner@example.test");
        await CreateMailboxWithEmailsAsync(factory, mailbox.Id, password: "old-password");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailbox.Id, "new-password", SyncJobType.ResyncAll, CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
            .ProcessAsync(job, "new-password", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        database.ChangeTracker.Clear();
        Assert.Empty(await database.EmailMessages.ToArrayAsync());
        Assert.Empty(await database.EmailLabels.ToArrayAsync());
        using var cipherWithNewPassword = new EmailBodyCipher(mailbox.Id, "new-password");
        Assert.True(cipherWithNewPassword.MatchesVerifier(
            (await database.Mailboxes.AsNoTracking().SingleAsync(item => item.Id == mailbox.Id)).BodyKeyVerifier!));
    }

    [Fact]
    public async Task ResyncAllClassifiesEmailsInBatchesOfOneHundred()
    {
        var classifier = new RecordingBatchEmailClassifier();
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(new TestImapMailboxClient());
            services.AddSingleton<IEmailClassifier>(classifier);
        });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, _, _) = await CreateMailboxWithEmailsAsync(factory, owner.Id, emailCount: 250);
        using var scope = factory.Services.CreateScope();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId, "app-secret", SyncJobType.ResyncAll, CancellationToken.None);
        var job = await scope.ServiceProvider.GetRequiredService<IJobQueue>()
            .ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None);

        await scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
            .ProcessAsync(job!, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(jobId, job!.Id);
        Assert.Equal([100, 100, 50], classifier.BatchSizes);
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var emails = await database.EmailMessages.AsNoTracking().ToArrayAsync();
        using var cipher = new EmailBodyCipher(mailboxId, "app-secret");
        Assert.All(emails, email =>
        {
            Assert.Equal($"Body {email.ImapUid}", cipher.Decrypt(email.Id, email.TextBody));
        });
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
        var activeJobId = await queue.EnqueueAsync(
            mailboxId,
            "app-secret",
            SyncJobType.Sync,
            CancellationToken.None);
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
        var owner = await factory.CreateMailboxAsync("owner@example.test");
        var (mailboxId, emailIds, oldCategoryId) = await CreateMailboxWithEmailsAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId,
            "app-secret",
            SyncJobType.ResyncAll,
            CancellationToken.None);
        var job = await scope.ServiceProvider.GetRequiredService<IJobQueue>()
            .ClaimNextAsync(TimeSpan.FromMinutes(2), CancellationToken.None);
        Assert.NotNull(job);
        Assert.Equal(jobId, job.Id);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
                .ProcessAsync(job, "app-secret", (_, _, _) => Task.CompletedTask, CancellationToken.None));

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
        Guid mailboxId,
        int emailCount = 2,
        string password = "app-secret")
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var group = new CategoryGroup { MailboxId = mailboxId, Name = "Support" };
        var category = new Category { Name = "Existing", CategoryGroup = group };
        var mailbox = await database.Mailboxes.SingleAsync(item => item.Id == mailboxId);
        mailbox.GroupAssignments.Add(new MailboxGroupAssignment
        {
            Mailbox = mailbox,
            CategoryGroup = group,
        });
        var emails = Enumerable.Range(1, emailCount)
            .Select(index => new EmailMessage
            {
                Mailbox = mailbox,
                UidValidity = 1,
                ImapUid = (uint)index,
                Sender = $"sender-{index}@example.test",
                Subject = $"Subject {index}",
                TextBody = $"Body {index}",
                ClassificationStatus = EmailClassificationStatus.Classified,
            })
            .ToArray();
        using var cipher = new EmailBodyCipher(mailboxId, password);
        mailbox.BodyKeyVerifier = cipher.CreateVerifier();
        foreach (var email in emails)
        {
            email.TextBody = cipher.Encrypt(email.Id, email.TextBody);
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
