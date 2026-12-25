using System.Data;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Services;

public sealed class ResyncProcessor(
    ApplicationDbContext database,
    IEmailClassifier classifier,
    ILogger<ResyncProcessor> logger)
{
    private const int ClassificationBatchSize = 100;

    public async Task ProcessAsync(
        SyncJob job,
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

        var emails = await database.EmailMessages
            .Where(email => email.MailboxId == mailbox.Id)
            .OrderBy(email => email.Id)
            .ToArrayAsync(cancellationToken);
        await reportProgress(0, emails.Length, cancellationToken);

        var processedCount = 0;
        foreach (var batch in emails.Chunk(ClassificationBatchSize))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var batchResults = categories.Length == 0
                ? null
                : await classifier.ClassifyBatchAsync(batch, categories, cancellationToken);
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
            }

            processedCount += batch.Length;
            await reportProgress(processedCount, emails.Length, cancellationToken);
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
        await database.EmailLabels
            .Where(label => database.EmailMessages.Any(
                email => email.Id == label.EmailMessageId && email.MailboxId == mailbox.Id))
            .ExecuteDeleteAsync(cancellationToken);
        var labelsToApply = await database.ResyncStagedLabels
            .Where(label => label.SyncJobId == storedJob.Id)
            .ToArrayAsync(cancellationToken);
        database.EmailLabels.AddRange(labelsToApply.Select(label => new EmailLabel
        {
            EmailMessageId = label.EmailMessageId,
            CategoryId = label.CategoryId,
            Probability = label.Probability,
            ModelName = label.ModelName,
            ClassifiedAt = label.ClassifiedAt,
        }));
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
        await transaction.CommitAsync(cancellationToken);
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
