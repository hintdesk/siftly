using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Hintdesk.Siftly.Api.Tests.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Hintdesk.Siftly.Api.Tests.Classification;

public sealed class ClassificationDebugLoggingTests
{
    [Theory]
    [InlineData(SyncJobType.Sync, true)]
    [InlineData(SyncJobType.ResyncAll, true)]
    [InlineData(SyncJobType.Sync, false)]
    [InlineData(SyncJobType.ResyncAll, false)]
    public async Task ClassificationDecisionsAreLoggedOnlyAtDebugLevel(SyncJobType jobType, bool debugEnabled)
    {
        const string sender = "private-sender@example.test";
        const string body = "private-email-body";
        const string password = "private-mailbox-password";
        var syncLogger = new CaptureLogger<EmailSyncProcessor>(debugEnabled);
        var resyncLogger = new CaptureLogger<ResyncProcessor>(debugEnabled);
        var imap = new TestImapMailboxClient
        {
            NewResult = new ImapFetchResult(1,
                [new ImapEmail(1, "message-id", sender, "private-subject", DateTimeOffset.UtcNow, body)]),
        };
        var classifier = new TestEmailClassifier((_, categories, _) =>
            Task.FromResult<IReadOnlyList<CategoryProbability>>(categories.Select(category =>
                new CategoryProbability(category.Id, category.Name switch
                {
                    "Match" => 0.9,
                    "Boundary" => 0.5,
                    _ => 0.1,
                }, "test-model")).ToArray()));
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
        var group = new CategoryGroup { MailboxId = mailbox.Id, Name = "Group" };
        var categories = new[] { "Match", "Boundary", "No match" }
            .Select(name => new Category { Name = name, Description = "private-description", CategoryGroup = group })
            .ToArray();
        database.AddRange(categories);
        database.MailboxGroupAssignments.Add(new MailboxGroupAssignment { MailboxId = mailbox.Id, CategoryGroup = group });
        if (jobType == SyncJobType.ResyncAll)
        {
            var email = new EmailMessage
            {
                MailboxId = mailbox.Id, UidValidity = 1, ImapUid = 1,
                Sender = sender, Subject = "private-subject",
            };
            using (var cipher = new EmailBodyCipher(mailbox.Id, password))
            {
                email.TextBody = cipher.Encrypt(email.Id, body);
            }
            database.EmailMessages.Add(email);
        }
        var job = new SyncJob { MailboxId = mailbox.Id, Type = jobType, Status = SyncJobStatus.Running };
        database.SyncJobs.Add(job);
        await database.SaveChangesAsync();

        if (jobType == SyncJobType.Sync)
        {
            await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
                .ProcessAsync(job, password, (_, _, _) => Task.CompletedTask, CancellationToken.None);
        }
        else
        {
            await scope.ServiceProvider.GetRequiredService<ResyncProcessor>()
                .ProcessAsync(job, password, (_, _, _) => Task.CompletedTask, CancellationToken.None);
        }

        var emailId = await database.EmailMessages.Select(email => email.Id).SingleAsync();
        var labels = await database.EmailLabels.AsNoTracking().ToListAsync();
        Assert.Equal(categories.Single(category => category.Name == "Match").Id, Assert.Single(labels).CategoryId);
        var entries = jobType == SyncJobType.Sync ? syncLogger.Entries : resyncLogger.Entries;
        if (!debugEnabled)
        {
            Assert.Empty(entries);
            return;
        }

        Assert.Equal(3, entries.Count);
        foreach (var category in categories)
        {
            var entry = Assert.Single(entries, item => Equals(item.Fields["CategoryId"], category.Id));
            Assert.Equal(LogLevel.Debug, entry.Level);
            Assert.Equal(job.Id, entry.Fields["JobId"]);
            Assert.Equal(emailId, entry.Fields["EmailId"]);
            Assert.Equal(category.CategoryGroupId, entry.Fields["CategoryGroupId"]);
            Assert.Equal(category.Name, entry.Fields["CategoryName"]);
            Assert.Equal("test-model", entry.Fields["ModelName"]);
            Assert.Equal(category.Name == "Match", entry.Fields["SelectedForLabel"]);
            Assert.Equal(category.Name == "Match" ? 0.9 : category.Name == "Boundary" ? 0.5 : 0.1,
                entry.Fields["Probability"]);
            Assert.DoesNotContain(sender, entry.Message);
            Assert.DoesNotContain(body, entry.Message);
            Assert.DoesNotContain(password, entry.Message);
            Assert.DoesNotContain("private-subject", entry.Message);
            Assert.DoesNotContain("private-description", entry.Message);
        }
    }

    private sealed class CaptureLogger<T>(bool debugEnabled) : ILogger<T>
    {
        public List<LogEntry> Entries { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => debugEnabled && logLevel == LogLevel.Debug;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            if (state is not IReadOnlyList<KeyValuePair<string, object?>> properties)
                throw new InvalidOperationException("Expected structured log fields.");
            var fields = properties.ToDictionary(item => item.Key, item => item.Value);
            Entries.Add(new LogEntry(logLevel, formatter(state, exception), fields));
        }
    }

    private sealed record LogEntry(LogLevel Level, string Message, Dictionary<string, object?> Fields);
}
