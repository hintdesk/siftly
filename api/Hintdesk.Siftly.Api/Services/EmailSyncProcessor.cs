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
        await reportProgress(0, messages.Length, cancellationToken);

        for (var index = 0; index < messages.Length; index++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var imapEmail = messages[index];
            var existingUid = await database.EmailMessages.AnyAsync(
                message =>
                    message.MailboxId == mailbox.Id &&
                    message.UidValidity == fetchResult.UidValidity &&
                    message.ImapUid == imapEmail.Uid,
                cancellationToken);
            var existingMessageId = !string.IsNullOrWhiteSpace(imapEmail.MessageId) &&
                await database.EmailMessages.AnyAsync(
                    message => message.MailboxId == mailbox.Id && message.MessageId == imapEmail.MessageId,
                    cancellationToken);

            if (!existingUid && !existingMessageId)
            {
                var email = new EmailMessage
                {
                    MailboxId = mailbox.Id,
                    UidValidity = fetchResult.UidValidity,
                    ImapUid = imapEmail.Uid,
                    MessageId = imapEmail.MessageId,
                    Sender = imapEmail.Sender,
                    Subject = imapEmail.Subject,
                    ReceivedAt = imapEmail.ReceivedAt,
                    TextBody = imapEmail.TextBody,
                    ClassificationStatus = EmailClassificationStatus.Unclassified,
                };
                database.EmailMessages.Add(email);
                await database.SaveChangesAsync(cancellationToken);
                importedCount++;

                if (categories.Length > 0)
                {
                    try
                    {
                        var probabilities = await classifier.ClassifyAsync(
                            email,
                            categories,
                            cancellationToken);
                        var labels = CreateLabels(email, categories, probabilities);
                        database.EmailLabels.AddRange(labels);
                        email.ClassificationStatus = EmailClassificationStatus.Classified;
                        email.ClassificationError = null;
                    }
                    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                    {
                        throw;
                    }
                    catch (FoundryConfigurationMissingException)
                    {
                        email.ClassificationStatus = EmailClassificationStatus.Failed;
                        email.ClassificationError = FoundryConfigurationMissingException.Description;
                        classificationFailures++;
                        foundrySettingsMissing = true;
                    }
                    catch (Exception exception)
                    {
                        email.ClassificationStatus = EmailClassificationStatus.Failed;
                        email.ClassificationError = "Classification failed.";
                        classificationFailures++;
                        logger.LogError(
                            "Classification failed for email {EmailId} in mailbox {MailboxId} ({ExceptionType}).",
                            email.Id,
                            mailbox.Id,
                            exception.GetType().Name);
                    }

                    await database.SaveChangesAsync(cancellationToken);
                }
            }

            mailbox.LastSyncedUid = mailbox.LastSyncedUid is null
                ? imapEmail.Uid
                : Math.Max(mailbox.LastSyncedUid.Value, imapEmail.Uid);
            await database.SaveChangesAsync(cancellationToken);
            await reportProgress(index + 1, messages.Length, cancellationToken);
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
