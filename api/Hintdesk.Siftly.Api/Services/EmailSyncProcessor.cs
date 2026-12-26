using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;

namespace Hintdesk.Siftly.Api.Services;

public sealed record EmailSyncResult(int ImportedCount, int ClassificationFailures, bool FoundrySettingsMissing);

public sealed class EmailSyncProcessor(
    ApplicationDbContext database,
    IImapMailboxClient imapClient,
    IEmailClassifier classifier,
    ILogger<EmailSyncProcessor> logger)
{
    private const int BatchSize = 100;

    public async Task<EmailSyncResult> ProcessAsync(
        SyncJob job,
        string password,
        Func<int, int?, CancellationToken, Task> reportProgress,
        CancellationToken cancellationToken)
    {
        var mailbox = await database.Mailboxes
            .Where(item => item.Id == job.MailboxId)
            .Include(item => item.GroupAssignments)
            .ThenInclude(assignment => assignment.CategoryGroup)
            .ThenInclude(group => group.Categories)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("The job mailbox no longer exists.");

        var settings = new ImapConnectionSettings(mailbox.Host, mailbox.Port, mailbox.Username, password);
        using var cipher = new EmailBodyCipher(mailbox.Id, password);
        if (job.Type == SyncJobType.ResyncAll)
        {
            // Verify the credentials before wiping anything.
            await imapClient.TestConnectionAsync(settings, cancellationToken);
            await ClearMailboxAsync(mailbox, cancellationToken);
        }
        else if (mailbox.BodyKeyVerifier is not null && !cipher.MatchesVerifier(mailbox.BodyKeyVerifier))
        {
            throw new MailboxBodyPasswordException();
        }
        await PrepareStoredBodiesAsync(mailbox, cipher, cancellationToken);

        var run = new ImportRun(
            mailbox,
            cipher,
            job,
            mailbox.GroupAssignments
                .Where(assignment => assignment.CategoryGroup.MailboxId == mailbox.Id)
                .SelectMany(assignment => assignment.CategoryGroup.Categories)
                .DistinctBy(category => category.Id)
                .ToArray(),
            reportProgress);

        if (job.Type == SyncJobType.Sync)
        {
            var fetchResult = await imapClient.FetchNewAsync(
                settings,
                new MailboxCursor(mailbox.LastUidValidity, mailbox.LastSyncedUid),
                cancellationToken);
            var messages = fetchResult.Messages.OrderBy(message => message.Uid).ToArray();
            await reportProgress(0, messages.Length, cancellationToken);
            foreach (var batch in messages.Chunk(BatchSize))
            {
                await ImportBatchAsync(
                    run, new ImapBatch(fetchResult.UidValidity, messages.Length, batch), cancellationToken);
            }
        }
        else
        {
            await reportProgress(0, null, cancellationToken);
            var cursor = await imapClient.FetchSinceBatchesAsync(
                settings,
                mailbox.SyncFromDate,
                BatchSize,
                (batch, token) => ImportBatchAsync(run, batch, token),
                cancellationToken);
            // Advance past older mail that was deliberately skipped, so the next Sync
            // does not fall back to downloading the whole inbox.
            if (mailbox.LastUidValidity != cursor.UidValidity)
            {
                mailbox.LastUidValidity = cursor.UidValidity;
                mailbox.LastSyncedUid = null;
            }
            if (cursor.LastUid is { } highestUid)
            {
                mailbox.LastSyncedUid = Math.Max(mailbox.LastSyncedUid ?? 0, highestUid);
            }
            await database.SaveChangesAsync(cancellationToken);
            if (run.CompletedCount == 0)
            {
                await reportProgress(0, 0, cancellationToken);
            }
        }

        return new EmailSyncResult(run.ImportedCount, run.ClassificationFailures, run.FoundrySettingsMissing);
    }

    private async Task ClearMailboxAsync(Mailbox mailbox, CancellationToken cancellationToken)
    {
        await database.EmailLabels
            .Where(label => label.EmailMessage.MailboxId == mailbox.Id)
            .ExecuteDeleteAsync(cancellationToken);
        await database.EmailMessages
            .Where(email => email.MailboxId == mailbox.Id)
            .ExecuteDeleteAsync(cancellationToken);
        mailbox.LastUidValidity = null;
        mailbox.LastSyncedUid = null;
        mailbox.BodyKeyVerifier = null;
        await database.SaveChangesAsync(cancellationToken);
    }

    private async Task ImportBatchAsync(ImportRun run, ImapBatch imapBatch, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var mailbox = run.Mailbox;
        var uidValidity = imapBatch.UidValidity;
        if (mailbox.LastUidValidity != uidValidity)
        {
            mailbox.LastUidValidity = uidValidity;
            mailbox.LastSyncedUid = null;
        }

        var messageBatch = imapBatch.Messages;
        var uids = messageBatch.Select(message => message.Uid).ToArray();
        var messageIds = messageBatch.Select(message => message.MessageId)
            .Where(id => !string.IsNullOrWhiteSpace(id)).ToArray();
        var existingEmails = await database.EmailMessages.Where(
            message =>
                message.MailboxId == mailbox.Id &&
                ((message.UidValidity == uidValidity && uids.Contains(message.ImapUid)) ||
                 (message.MessageId != null && messageIds.Contains(message.MessageId))))
            .ToListAsync(cancellationToken);
        var emailsToClassify = new List<EmailMessage>();
        foreach (var imapEmail in messageBatch)
        {
            var existingEmail = existingEmails.FirstOrDefault(message =>
                (message.UidValidity == uidValidity && message.ImapUid == imapEmail.Uid) ||
                (!string.IsNullOrWhiteSpace(imapEmail.MessageId) && message.MessageId == imapEmail.MessageId));
            if (existingEmail is null)
            {
                var email = new EmailMessage
                {
                    MailboxId = mailbox.Id,
                    UidValidity = uidValidity,
                    ImapUid = imapEmail.Uid,
                    MessageId = imapEmail.MessageId,
                    Sender = imapEmail.Sender,
                    Subject = imapEmail.Subject,
                    ReceivedAt = imapEmail.ReceivedAt.ToUniversalTime(),
                    ClassificationStatus = EmailClassificationStatus.Unclassified,
                };
                email.TextBody = run.Cipher.Encrypt(email.Id, imapEmail.TextBody);
                database.EmailMessages.Add(email);
                existingEmails.Add(email);
                run.ImportedCount++;
                if (run.Categories.Length > 0)
                {
                    emailsToClassify.Add(email);
                    run.ClassificationIds.Add(email.Id);
                }
            }
            else if (run.Categories.Length > 0 &&
                     existingEmail.ClassificationStatus != EmailClassificationStatus.Classified &&
                     run.ClassificationIds.Add(existingEmail.Id))
            {
                emailsToClassify.Add(existingEmail);
            }

            mailbox.LastSyncedUid = mailbox.LastSyncedUid is null
                ? imapEmail.Uid
                : Math.Max(mailbox.LastSyncedUid.Value, imapEmail.Uid);
        }
        await database.SaveChangesAsync(cancellationToken);

        if (emailsToClassify.Count > 0)
        {
            await ClassifyAsync(run, emailsToClassify, cancellationToken);
            await database.SaveChangesAsync(cancellationToken);
        }

        foreach (var entry in database.ChangeTracker.Entries()
            .Where(entry => entry.Entity is EmailMessage or EmailLabel).ToArray())
        {
            entry.State = EntityState.Detached;
        }
        run.CompletedCount += messageBatch.Count;
        await run.ReportProgress(run.CompletedCount, imapBatch.TotalCount, cancellationToken);
    }

    private async Task ClassifyAsync(ImportRun run, IReadOnlyList<EmailMessage> batch, CancellationToken cancellationToken)
    {
        try
        {
            var batchResults = await classifier.ClassifyBatchAsync(
                batch.Select(run.Cipher.ForClassification).ToArray(),
                run.Categories,
                cancellationToken);
            var batchLabels = new List<EmailLabel>();
            foreach (var email in batch)
            {
                if (!batchResults.TryGetValue(email.Id, out var probabilities))
                {
                    throw new InvalidOperationException(
                        $"The classifier omitted email '{email.Id}' from the batch response.");
                }

                var selected = ClassificationSelector.Select(run.Categories, probabilities);
                batchLabels.AddRange(selected.Select(probability => new EmailLabel
                {
                    EmailMessageId = email.Id,
                    CategoryId = probability.CategoryId,
                    Probability = (decimal)probability.Probability,
                    ModelName = probability.ModelName,
                    ClassifiedAt = DateTimeOffset.UtcNow,
                }));
                ClassificationDecisionLog.Write(logger, run.Job, email, run.Categories, probabilities, selected);
                email.ClassificationStatus = EmailClassificationStatus.Classified;
                email.ClassificationError = null;
            }
            database.EmailLabels.AddRange(batchLabels);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (FoundryConfigurationMissingException)
        {
            foreach (var email in batch)
            {
                email.ClassificationStatus = EmailClassificationStatus.Failed;
                email.ClassificationError = FoundryConfigurationMissingException.Description;
            }
            run.ClassificationFailures += batch.Count;
            run.FoundrySettingsMissing = true;
        }
        catch (Exception exception)
        {
            foreach (var email in batch)
            {
                email.ClassificationStatus = EmailClassificationStatus.Failed;
                email.ClassificationError = "Classification failed.";
            }
            run.ClassificationFailures += batch.Count;
            logger.LogError(
                "Classification failed for batch of {EmailCount} emails in mailbox {MailboxId} ({ExceptionType}).",
                batch.Count,
                run.Mailbox.Id,
                exception.GetType().Name);
        }
    }

    private async Task PrepareStoredBodiesAsync(
        Mailbox mailbox,
        EmailBodyCipher cipher,
        CancellationToken cancellationToken)
    {
        var offset = 0;
        while (true)
        {
            var encrypted = await database.EmailMessages.AsNoTracking()
                .Where(email => email.MailboxId == mailbox.Id)
                .OrderBy(email => email.Id)
                .Skip(offset)
                .Take(BatchSize)
                .ToArrayAsync(cancellationToken);
            foreach (var email in encrypted)
            {
                cipher.Decrypt(email.Id, email.TextBody);
            }
            if (encrypted.Length < BatchSize)
            {
                break;
            }
            offset += encrypted.Length;
        }

        if (mailbox.BodyKeyVerifier is null)
        {
            mailbox.BodyKeyVerifier = cipher.CreateVerifier();
            await database.SaveChangesAsync(cancellationToken);
        }
    }

    private sealed class ImportRun(
        Mailbox mailbox,
        EmailBodyCipher cipher,
        SyncJob job,
        Category[] categories,
        Func<int, int?, CancellationToken, Task> reportProgress)
    {
        public Mailbox Mailbox { get; } = mailbox;
        public EmailBodyCipher Cipher { get; } = cipher;
        public SyncJob Job { get; } = job;
        public Category[] Categories { get; } = categories;
        public Func<int, int?, CancellationToken, Task> ReportProgress { get; } = reportProgress;
        public HashSet<Guid> ClassificationIds { get; } = [];
        public int ImportedCount { get; set; }
        public int CompletedCount { get; set; }
        public int ClassificationFailures { get; set; }
        public bool FoundrySettingsMissing { get; set; }
    }
}
