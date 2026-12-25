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
            .ProcessAsync(job!, (_, _, _) => Task.CompletedTask, CancellationToken.None);

        Assert.Equal(jobId, job!.Id);
        Assert.Equal([100, 100, 50], classifier.BatchSizes);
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
        Guid mailboxId,
        int emailCount = 2)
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
