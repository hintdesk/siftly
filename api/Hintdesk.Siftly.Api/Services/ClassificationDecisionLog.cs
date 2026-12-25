using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

internal static class ClassificationDecisionLog
{
    public static void Write(
        ILogger logger,
        SyncJob job,
        EmailMessage email,
        IReadOnlyList<Category> categories,
        IReadOnlyList<CategoryProbability> probabilities,
        IReadOnlyList<CategoryProbability> selected)
    {
        if (!logger.IsEnabled(LogLevel.Debug))
        {
            return;
        }

        var categoryById = categories.ToDictionary(category => category.Id);
        var selectedIds = selected.Select(item => item.CategoryId).ToHashSet();
        foreach (var probability in probabilities)
        {
            var category = categoryById[probability.CategoryId];
            logger.LogDebug(
                "Classification decision for job {JobId}, email {EmailId}, group {CategoryGroupId}, category {CategoryName} ({CategoryId}): model {ModelName}, probability {Probability}, selected for label {SelectedForLabel}.",
                job.Id, email.Id, category.CategoryGroupId, category.Name, category.Id,
                probability.ModelName, probability.Probability, selectedIds.Contains(category.Id));
        }
    }
}
