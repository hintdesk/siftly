using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Hintdesk.Siftly.Api.Tests.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hintdesk.Siftly.Api.Tests.Classification;

public sealed class GroupClassificationTests
{
    [Theory]
    [InlineData(SyncJobType.InitialImport, false)]
    [InlineData(SyncJobType.Sync, false)]
    [InlineData(SyncJobType.ResyncAll, false)]
    [InlineData(SyncJobType.ResyncAll, true)]
    public async Task HighestScoringCategoryIsSelectedInEachGroup(SyncJobType type, bool legacySnapshot)
    {
        var syncLogger = new CaptureLogger<EmailSyncProcessor>();
        var resyncLogger = new CaptureLogger<ResyncProcessor>();
        var message = new ImapEmail(1, "message-id", "sender@example.test", "subject",
            DateTimeOffset.UtcNow, "body");
        var imap = new TestImapMailboxClient
        {
            LatestResult = new ImapFetchResult(1, [message]),
            NewResult = new ImapFetchResult(1, [message]),
        };
        var classifier = new TestEmailClassifier((_, categories, _) =>
            Task.FromResult<IReadOnlyList<CategoryProbability>>(categories.Reverse().Select(category =>
                new CategoryProbability(category.Id, category.Name switch
                {
                    "High" => 0.94,
                    "Also high" => 0.62,
                    "Low winner" => 0.3,
                    "Lower" => 0.1,
                    _ => 0.2,
                }, "model")).ToArray()));
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(imap);
            services.AddSingleton<IEmailClassifier>(classifier);
            services.AddSingleton<ILogger<EmailSyncProcessor>>(syncLogger);
            services.AddSingleton<ILogger<ResyncProcessor>>(resyncLogger);
        });
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Inbox");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var groups = Enumerable.Range(1, 3)
            .Select(index => new CategoryGroup { MailboxId = mailbox.Id, Name = $"Group {index}" })
            .ToArray();
        var categories = new[]
        {
            CreateCategory(1, "High", groups[0]),
            CreateCategory(2, "Also high", groups[0]),
            CreateCategory(3, "Low winner", groups[1]),
            CreateCategory(4, "Lower", groups[1]),
            CreateCategory(5, "Tie winner", groups[2]),
            CreateCategory(6, "Tie loser", groups[2]),
        };
        database.AddRange(categories);
        database.MailboxGroupAssignments.AddRange(groups.Select(group => new MailboxGroupAssignment
        {
            MailboxId = mailbox.Id,
            CategoryGroup = group,
        }));
        var job = new SyncJob { MailboxId = mailbox.Id, Type = type, Status = SyncJobStatus.Running };
        if (legacySnapshot)
        {
            job.CategorySnapshotJson = JsonSerializer.Serialize(categories.Select(category => new
            {
                category.Id, category.Name, category.Description,
            }));
        }
        database.SyncJobs.Add(job);
        if (type == SyncJobType.ResyncAll)
        {
            var oldEmail = new EmailMessage
            {
                MailboxId = mailbox.Id, UidValidity = 1, ImapUid = 1,
                Sender = "sender@example.test", Subject = "subject",
            };
            using (var cipher = new EmailBodyCipher(mailbox.Id, "password"))
            {
                oldEmail.TextBody = cipher.Encrypt(oldEmail.Id, "body");
            }
            oldEmail.Labels.Add(new EmailLabel { Category = categories[0], Probability = 0.94m, ModelName = "old" });
            oldEmail.Labels.Add(new EmailLabel { Category = categories[1], Probability = 0.62m, ModelName = "old" });
            database.EmailMessages.Add(oldEmail);
        }
        await database.SaveChangesAsync();
        database.ChangeTracker.Clear();

        if (type == SyncJobType.ResyncAll)
        {
            await scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
                .ProcessAsync(job, "password", (_, _, _) => Task.CompletedTask, CancellationToken.None);
        }
        else
        {
            await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
                .ProcessAsync(job, "password", (_, _, _) => Task.CompletedTask, CancellationToken.None);
        }

        var expectedIds = new[] { categories[0].Id, categories[2].Id, categories[4].Id };
        var labels = await database.EmailLabels.AsNoTracking().ToListAsync();
        Assert.Equal(expectedIds.Order(), labels.Select(label => label.CategoryId).Order());
        var entries = type == SyncJobType.ResyncAll ? resyncLogger.Entries : syncLogger.Entries;
        Assert.Equal(categories.Length, entries.Count);
        foreach (var category in categories)
        {
            var entry = Assert.Single(entries, item => Equals(item["CategoryId"], category.Id));
            Assert.Equal(expectedIds.Contains(category.Id), entry["SelectedForLabel"]);
        }
    }

    private static Category CreateCategory(int id, string name, CategoryGroup group) => new()
    {
        Id = Guid.Parse($"00000000-0000-0000-0000-{id:000000000000}"),
        Name = name,
        CategoryGroup = group,
    };

    private sealed class CaptureLogger<T> : ILogger<T>
    {
        public List<Dictionary<string, object?>> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel == LogLevel.Debug;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            if (state is not IReadOnlyList<KeyValuePair<string, object?>> properties)
                throw new InvalidOperationException("Expected structured log fields.");
            Entries.Add(properties.ToDictionary(item => item.Key, item => item.Value));
        }
    }
}
