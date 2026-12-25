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
    MailboxSecretProtector secretProtector,
    ILogger<EmailSyncProcessor> logger)
{
    private const int ClassificationBatchSize = 100;

    public async Task<EmailSyncResult> ProcessAsync(
        SyncJob job,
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

        var settings = new ImapConnectionSettings(
            mailbox.Host,
            mailbox.Port,
            mailbox.Username,
            secretProtector.Unprotect(mailbox.EncryptedPassword));
        var fetchResult = job.Type == SyncJobType.InitialImport
            ? await imapClient.FetchLatestAsync(settings, 10, cancellationToken)
            : await imapClient.FetchNewAsync(
                settings,
                new MailboxCursor(mailbox.LastUidValidity, mailbox.LastSyncedUid),
                cancellationToken);
        var categories = mailbox.GroupAssignments
            .Where(assignment => assignment.CategoryGroup.OwnerUserId == mailbox.OwnerUserId)
            .SelectMany(assignment => assignment.CategoryGroup.Categories)
            .DistinctBy(category => category.Id)
            .ToArray();

        if (mailbox.LastUidValidity != fetchResult.UidValidity)
        {
            mailbox.LastUidValidity = fetchResult.UidValidity;
            mailbox.LastSyncedUid = null;
            await database.SaveChangesAsync(cancellationToken);
        }

        var importedCount = 0;
        var classificationFailures = 0;
        var foundrySettingsMissing = false;
        var messages = fetchResult.Messages.OrderBy(message => message.Uid).ToArray();
        var emailsToClassify = new List<EmailMessage>();
        var completedCount = 0;
        await reportProgress(0, messages.Length, cancellationToken);

        for (var index = 0; index < messages.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var imapEmail = messages[index];
            var existingEmail = await database.EmailMessages.FirstOrDefaultAsync(
                message =>
                    message.MailboxId == mailbox.Id &&
                    ((message.UidValidity == fetchResult.UidValidity &&
                      message.ImapUid == imapEmail.Uid) ||
                     (!string.IsNullOrWhiteSpace(imapEmail.MessageId) &&
                      message.MessageId == imapEmail.MessageId)),
                cancellationToken);

            if (existingEmail is null)
            {
                var email = new EmailMessage
                {
                    MailboxId = mailbox.Id,
                    UidValidity = fetchResult.UidValidity,
                    ImapUid = imapEmail.Uid,
                    MessageId = imapEmail.MessageId,
                    Sender = imapEmail.Sender,
                    Subject = imapEmail.Subject,
                    ReceivedAt = imapEmail.ReceivedAt.ToUniversalTime(),
                    TextBody = imapEmail.TextBody,
                    ClassificationStatus = EmailClassificationStatus.Unclassified,
                };
                database.EmailMessages.Add(email);
                await database.SaveChangesAsync(cancellationToken);
                importedCount++;
                if (categories.Length > 0)
                {
                    emailsToClassify.Add(email);
                }
            }
            else if (categories.Length > 0 &&
                     existingEmail.ClassificationStatus != EmailClassificationStatus.Classified)
            {
                emailsToClassify.Add(existingEmail);
            }

            mailbox.LastSyncedUid = mailbox.LastSyncedUid is null
                ? imapEmail.Uid
                : Math.Max(mailbox.LastSyncedUid.Value, imapEmail.Uid);
            await database.SaveChangesAsync(cancellationToken);
            var requiresClassification =
                (existingEmail is null || existingEmail.ClassificationStatus != EmailClassificationStatus.Classified) &&
                categories.Length > 0;
            if (!requiresClassification)
            {
                completedCount++;
                await reportProgress(completedCount, messages.Length, cancellationToken);
            }
        }

        if (categories.Length > 0)
        {
            foreach (var batch in emailsToClassify.Chunk(ClassificationBatchSize))
            {
                try
                {
                    var batchResults = await classifier.ClassifyBatchAsync(
                        batch,
                        categories,
                        cancellationToken);
                    var batchLabels = new List<EmailLabel>();
                    foreach (var email in batch)
                    {
                        if (!batchResults.TryGetValue(email.Id, out var probabilities))
                        {
                            throw new InvalidOperationException(
                                $"The classifier omitted email '{email.Id}' from the batch response.");
                        }

                        batchLabels.AddRange(CreateLabels(email, categories, probabilities));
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
                    classificationFailures += batch.Length;
                    foundrySettingsMissing = true;
                }
                catch (Exception exception)
                {
                    foreach (var email in batch)
                    {
                        email.ClassificationStatus = EmailClassificationStatus.Failed;
                        email.ClassificationError = "Classification failed.";
                    }
                    classificationFailures += batch.Length;
                    logger.LogError(
                        "Classification failed for batch of {EmailCount} emails in mailbox {MailboxId} ({ExceptionType}).",
                        batch.Length,
                        mailbox.Id,
                        exception.GetType().Name);
                }

                await database.SaveChangesAsync(cancellationToken);
                completedCount += batch.Length;
                await reportProgress(completedCount, messages.Length, cancellationToken);
            }
        }

        return new EmailSyncResult(importedCount, classificationFailures, foundrySettingsMissing);
    }

    private static IReadOnlyList<EmailLabel> CreateLabels(
        EmailMessage email,
        IReadOnlyList<Category> categories,
        IReadOnlyList<CategoryProbability> probabilities)
    {
        var categoryIds = categories.Select(category => category.Id).ToHashSet();
        var seenCategoryIds = new HashSet<Guid>();
        var labels = new List<EmailLabel>();
        foreach (var probability in probabilities)
        {
            if (!categoryIds.Contains(probability.CategoryId) ||
                !seenCategoryIds.Add(probability.CategoryId) ||
                !double.IsFinite(probability.Probability) ||
                probability.Probability is < 0 or > 1 ||
                string.IsNullOrWhiteSpace(probability.ModelName) ||
                probability.ModelName.Length > 120)
            {
                throw new InvalidOperationException("The classifier returned an invalid category result.");
            }

            if (probability.Probability > 0.5)
            {
                labels.Add(new EmailLabel
                {
                    EmailMessageId = email.Id,
                    CategoryId = probability.CategoryId,
                    Probability = (decimal)probability.Probability,
                    ModelName = probability.ModelName,
                    ClassifiedAt = DateTimeOffset.UtcNow,
                });
            }
        }

        return labels;
    }
}
