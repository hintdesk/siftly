using System.Data;
using System.Security.Cryptography;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Services;

public sealed class ResyncProcessor(
    ApplicationDbContext database,
    IImapMailboxClient imapClient,
    IEmailClassifier classifier,
    ILogger<ResyncProcessor> logger)
{
    private const int ClassificationBatchSize = 100;

    public async Task ProcessAsync(
        SyncJob job,
        string password,
        Func<int, int?, CancellationToken, Task> reportProgress,
        CancellationToken cancellationToken)
    {
        if (job.Type != SyncJobType.ResyncAll)
        {
            throw new InvalidOperationException("The job is not a Resync-all job.");
        }

        var storedJob = await database.SyncJobs
            .SingleOrDefaultAsync(candidate => candidate.Id == job.Id, cancellationToken)
            ?? throw new InvalidOperationException("The Resync-all job no longer exists.");
        var mailbox = await database.Mailboxes
            .Where(item => item.Id == storedJob.MailboxId)
            .Include(item => item.GroupAssignments)
            .ThenInclude(assignment => assignment.CategoryGroup)
            .ThenInclude(group => group.Categories)
            .SingleOrDefaultAsync(cancellationToken)
            ?? throw new InvalidOperationException("The job mailbox no longer exists.");
        var connection = new ImapConnectionSettings(mailbox.Host, mailbox.Port, mailbox.Username, password);
        await imapClient.TestConnectionAsync(connection, cancellationToken);
        using var cipher = new EmailBodyCipher(mailbox.Id, password);

        var snapshots = ReadOrCreateCategorySnapshot(storedJob, mailbox);
        await database.SaveChangesAsync(cancellationToken);
        var legacyIds = snapshots.Where(snapshot => snapshot.CategoryGroupId == Guid.Empty)
            .Select(snapshot => snapshot.Id).ToArray();
        var legacyGroups = await database.Categories.AsNoTracking()
            .Where(category => legacyIds.Contains(category.Id) && category.CategoryGroup.MailboxId == mailbox.Id)
            .ToDictionaryAsync(category => category.Id, category => category.CategoryGroupId, cancellationToken);
        var categories = snapshots
            .Select(snapshot => new Category
            {
                Id = snapshot.Id,
                CategoryGroupId = snapshot.CategoryGroupId != Guid.Empty
                    ? snapshot.CategoryGroupId
                    : legacyGroups.TryGetValue(snapshot.Id, out var groupId)
                        ? groupId
                        : throw new InvalidOperationException("A category in the Resync-all snapshot no longer exists."),
                Name = snapshot.Name,
                Description = snapshot.Description,
            })
            .ToArray();
        var categoryIds = categories.Select(category => category.Id).ToHashSet();
        var allMailboxJobIds = await database.SyncJobs
            .Where(candidate => candidate.MailboxId == mailbox.Id)
            .Select(candidate => candidate.Id)
            .ToArrayAsync(cancellationToken);
        await database.ResyncStagedLabels
            .Where(label => allMailboxJobIds.Contains(label.SyncJobId))
            .ExecuteDeleteAsync(cancellationToken);
        await database.ResyncStagedBodies
            .Where(body => allMailboxJobIds.Contains(body.SyncJobId))
            .ExecuteDeleteAsync(cancellationToken);

        var reload = mailbox.BodyKeyVerifier is not null && !cipher.MatchesVerifier(mailbox.BodyKeyVerifier);
        if (reload)
        {
            await EnsureNoBodiesDecryptAsync(mailbox.Id, cipher, cancellationToken);
            await StageReloadedBodiesAsync(storedJob.Id, mailbox.Id, connection, cipher, cancellationToken);
        }
        else
        {
            await VerifyStoredBodiesAsync(mailbox.Id, cipher, cancellationToken);
        }

        var emailQuery = database.EmailMessages.AsNoTracking()
            .Where(email => email.MailboxId == mailbox.Id);
        if (reload)
        {
            emailQuery = emailQuery.Where(email => database.ResyncStagedBodies.Any(body =>
                body.SyncJobId == storedJob.Id && body.EmailMessageId == email.Id));
        }
        var emailCount = await emailQuery.CountAsync(cancellationToken);
        await reportProgress(0, emailCount, cancellationToken);

        var processedCount = 0;
        while (processedCount < emailCount)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batch = await emailQuery.OrderBy(email => email.Id)
                .Skip(processedCount)
                .Take(ClassificationBatchSize)
                .ToArrayAsync(cancellationToken);
            var ids = batch.Select(email => email.Id).ToArray();
            var stagedBodies = await database.ResyncStagedBodies.AsNoTracking()
                .Where(body => body.SyncJobId == storedJob.Id && ids.Contains(body.EmailMessageId))
                .ToDictionaryAsync(body => body.EmailMessageId, body => body.EncryptedBody, cancellationToken);
            foreach (var email in batch)
            {
                if (stagedBodies.TryGetValue(email.Id, out var encryptedBody))
                {
                    email.TextBody = encryptedBody;
                }
            }
            var batchResults = categories.Length == 0
                ? null
                : await classifier.ClassifyBatchAsync(
                    batch.Select(cipher.ForClassification).ToArray(), categories, cancellationToken);
            var stagedLabels = new List<ResyncStagedLabel>();
            foreach (var email in batch)
            {
                var probabilities = categories.Length == 0
                    ? Array.Empty<CategoryProbability>()
                    : batchResults!.TryGetValue(email.Id, out var result)
                        ? result
                        : throw new InvalidOperationException(
                            $"The classifier omitted email '{email.Id}' from the batch response.");
                var selected = ClassificationSelector.Select(categories, probabilities);
                stagedLabels.AddRange(selected.Select(probability => new ResyncStagedLabel
                {
                    SyncJobId = storedJob.Id,
                    EmailMessageId = email.Id,
                    CategoryId = probability.CategoryId,
                    Probability = (decimal)probability.Probability,
                    ModelName = probability.ModelName,
                    ClassifiedAt = DateTimeOffset.UtcNow,
                }));
                ClassificationDecisionLog.Write(logger, storedJob, email, categories, probabilities, selected);
            }

            if (stagedLabels.Count > 0)
            {
                database.ResyncStagedLabels.AddRange(stagedLabels);
                await database.SaveChangesAsync(cancellationToken);
                foreach (var label in stagedLabels)
                {
                    database.Entry(label).State = EntityState.Detached;
                }
            }

            processedCount += batch.Length;
            await reportProgress(processedCount, emailCount, cancellationToken);
        }

        var existingCategoryIds = await database.Categories
            .Where(category => categoryIds.Contains(category.Id))
            .Select(category => category.Id)
            .ToArrayAsync(cancellationToken);
        if (existingCategoryIds.Length != categoryIds.Count)
        {
            throw new InvalidOperationException(
                "A category in the Resync-all snapshot no longer exists.");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(
            IsolationLevel.Serializable,
            cancellationToken);
        mailbox.BodyKeyVerifier = cipher.CreateVerifier();
        if (reload)
        {
            await database.EmailMessages
                .Where(email => email.MailboxId == mailbox.Id &&
                    !database.ResyncStagedBodies.Any(body =>
                        body.SyncJobId == storedJob.Id && body.EmailMessageId == email.Id))
                .ExecuteDeleteAsync(cancellationToken);
        }
        await ApplyStagedBodiesAsync(storedJob.Id, cancellationToken);
        await database.EmailLabels
            .Where(label => database.EmailMessages.Any(
                email => email.Id == label.EmailMessageId && email.MailboxId == mailbox.Id))
            .ExecuteDeleteAsync(cancellationToken);
        await ApplyStagedLabelsAsync(storedJob.Id, cancellationToken);
        await database.EmailMessages
            .Where(email => email.MailboxId == mailbox.Id)
            .ExecuteUpdateAsync(updates => updates
                .SetProperty(
                    email => email.ClassificationStatus,
                    categories.Length == 0
                        ? EmailClassificationStatus.Unclassified
                        : EmailClassificationStatus.Classified)
                .SetProperty(email => email.ClassificationError, (string?)null),
                cancellationToken);
        await database.SaveChangesAsync(cancellationToken);
        await database.ResyncStagedLabels
            .Where(label => label.SyncJobId == storedJob.Id)
            .ExecuteDeleteAsync(cancellationToken);
        await database.ResyncStagedBodies
            .Where(body => body.SyncJobId == storedJob.Id)
            .ExecuteDeleteAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task EnsureNoBodiesDecryptAsync(
        Guid mailboxId, EmailBodyCipher cipher, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (true)
        {
            var batch = await database.EmailMessages.AsNoTracking()
                .Where(email => email.MailboxId == mailboxId)
                .OrderBy(email => email.Id).Skip(offset).Take(ClassificationBatchSize)
                .ToArrayAsync(cancellationToken);
            foreach (var email in batch)
            {
                var decryptable = true;
                try
                {
                    cipher.Decrypt(email.Id, email.TextBody);
                }
                catch (CryptographicException)
                {
                    decryptable = false;
                }
                if (decryptable)
                {
                    throw new CryptographicException("The mailbox key verifier is inconsistent with stored email bodies.");
                }
            }
            if (batch.Length < ClassificationBatchSize)
            {
                return;
            }
            offset += batch.Length;
        }
    }

    private async Task VerifyStoredBodiesAsync(
        Guid mailboxId, EmailBodyCipher cipher, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (true)
        {
            var batch = await database.EmailMessages.AsNoTracking()
                .Where(email => email.MailboxId == mailboxId)
                .OrderBy(email => email.Id).Skip(offset).Take(ClassificationBatchSize)
                .ToArrayAsync(cancellationToken);
            foreach (var email in batch)
            {
                cipher.Decrypt(email.Id, email.TextBody);
            }
            if (batch.Length < ClassificationBatchSize)
            {
                return;
            }
            offset += batch.Length;
        }
    }

    private async Task StageReloadedBodiesAsync(
        Guid jobId,
        Guid mailboxId,
        ImapConnectionSettings connection,
        EmailBodyCipher cipher,
        CancellationToken cancellationToken)
    {
        var emails = await database.EmailMessages.AsNoTracking()
            .Where(email => email.MailboxId == mailboxId)
            .Select(email => new { email.Id, email.UidValidity, email.ImapUid, email.MessageId })
            .ToArrayAsync(cancellationToken);
        var byUid = emails.ToDictionary(email => (email.UidValidity, email.ImapUid));
        var byMessageId = emails.Where(email => !string.IsNullOrWhiteSpace(email.MessageId))
            .GroupBy(email => email.MessageId!)
            .ToDictionary(group => group.Key, group => group.ToArray(), StringComparer.Ordinal);
        var seen = new HashSet<Guid>();
        var serverHasMessages = false;
        var uidValidity = await imapClient.FetchAllBatchesAsync(
            connection, ClassificationBatchSize, async (validity, batch, token) =>
            {
                serverHasMessages |= batch.Count > 0;
                var bodies = new List<(Guid Id, string Body)>();
                foreach (var message in batch)
                {
                    byUid.TryGetValue((validity, message.Uid), out var email);
                    if (email is null && !string.IsNullOrWhiteSpace(message.MessageId) &&
                        byMessageId.TryGetValue(message.MessageId, out var matches))
                    {
                        if (matches.Length != 1)
                        {
                            throw new InvalidOperationException("Cannot safely match duplicate message IDs during reload.");
                        }
                        email = matches[0];
                    }
                    if (email is null)
                    {
                        continue;
                    }
                    if (!seen.Add(email.Id))
                    {
                        throw new InvalidOperationException("Cannot safely match duplicate messages during reload.");
                    }
                    bodies.Add((email.Id, cipher.Encrypt(email.Id, message.TextBody)));
                }
                await StageBodiesAsync(jobId, bodies, token);
            }, cancellationToken);
        if (serverHasMessages && emails.Any(email =>
                !seen.Contains(email.Id) && email.UidValidity != uidValidity &&
                string.IsNullOrWhiteSpace(email.MessageId)))
        {
            throw new InvalidOperationException("Cannot safely identify emails after the mailbox UID validity changed.");
        }
    }

    private async Task StageBodiesAsync(
        Guid jobId, IEnumerable<(Guid Id, string Body)> bodies, CancellationToken cancellationToken)
    {
        var staged = bodies.Select(body => new ResyncStagedBody
        {
            SyncJobId = jobId, EmailMessageId = body.Id, EncryptedBody = body.Body,
        }).ToArray();
        if (staged.Length == 0)
        {
            return;
        }
        database.ResyncStagedBodies.AddRange(staged);
        await database.SaveChangesAsync(cancellationToken);
        foreach (var body in staged)
        {
            database.Entry(body).State = EntityState.Detached;
        }
    }

    private async Task ApplyStagedLabelsAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (true)
        {
            var staged = await database.ResyncStagedLabels.AsNoTracking()
                .Where(label => label.SyncJobId == jobId)
                .OrderBy(label => label.EmailMessageId).ThenBy(label => label.CategoryId)
                .Skip(offset).Take(ClassificationBatchSize)
                .ToArrayAsync(cancellationToken);
            if (staged.Length == 0)
            {
                return;
            }
            var labels = staged.Select(label => new EmailLabel
            {
                EmailMessageId = label.EmailMessageId,
                CategoryId = label.CategoryId,
                Probability = label.Probability,
                ModelName = label.ModelName,
                ClassifiedAt = label.ClassifiedAt,
            }).ToArray();
            database.EmailLabels.AddRange(labels);
            await database.SaveChangesAsync(cancellationToken);
            foreach (var label in labels)
            {
                database.Entry(label).State = EntityState.Detached;
            }
            offset += staged.Length;
        }
    }

    private async Task ApplyStagedBodiesAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (true)
        {
            var staged = await database.ResyncStagedBodies.AsNoTracking()
                .Where(body => body.SyncJobId == jobId)
                .OrderBy(body => body.EmailMessageId).Skip(offset).Take(ClassificationBatchSize)
                .ToArrayAsync(cancellationToken);
            if (staged.Length == 0)
            {
                return;
            }
            var ids = staged.Select(body => body.EmailMessageId).ToArray();
            var emails = await database.EmailMessages.Where(email => ids.Contains(email.Id))
                .ToDictionaryAsync(email => email.Id, cancellationToken);
            foreach (var body in staged)
            {
                var email = emails[body.EmailMessageId];
                email.TextBody = body.EncryptedBody;
            }
            await database.SaveChangesAsync(cancellationToken);
            foreach (var email in emails.Values)
            {
                database.Entry(email).State = EntityState.Detached;
            }
            offset += staged.Length;
        }
    }

    private static IReadOnlyList<CategorySnapshot> ReadOrCreateCategorySnapshot(
        SyncJob job,
        Mailbox mailbox)
    {
        if (job.CategorySnapshotJson is not null)
        {
            return JsonSerializer.Deserialize<CategorySnapshot[]>(job.CategorySnapshotJson)
                ?? throw new InvalidOperationException("The Resync-all category snapshot is invalid.");
        }

        var snapshots = mailbox.GroupAssignments
            .Where(assignment => assignment.CategoryGroup.MailboxId == mailbox.Id)
            .SelectMany(assignment => assignment.CategoryGroup.Categories)
            .DistinctBy(category => category.Id)
            .OrderBy(category => category.Id)
            .Select(category => new CategorySnapshot(
                category.Id,
                category.Name,
                category.Description,
                category.CategoryGroupId))
            .ToArray();
        job.CategorySnapshotJson = JsonSerializer.Serialize(snapshots);
        return snapshots;
    }

    private sealed record CategorySnapshot(Guid Id, string Name, string? Description, Guid CategoryGroupId);
}
