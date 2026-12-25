using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

internal static class ClassificationSelector
{
    public static IReadOnlyList<CategoryProbability> Select(
        IReadOnlyList<Category> categories,
        IReadOnlyList<CategoryProbability> probabilities)
    {
        if (probabilities.Count != categories.Count)
        {
            throw new InvalidOperationException("The classifier returned an incomplete category response.");
        }

        var groupsByCategory = categories.ToDictionary(category => category.Id, category => category.CategoryGroupId);
        var seen = new HashSet<Guid>();
        var winners = new Dictionary<Guid, CategoryProbability>();
        foreach (var probability in probabilities)
        {
            if (!groupsByCategory.TryGetValue(probability.CategoryId, out var groupId) ||
                groupId == Guid.Empty ||
                !seen.Add(probability.CategoryId) ||
                !double.IsFinite(probability.Probability) ||
                probability.Probability is < 0 or > 1 ||
                string.IsNullOrWhiteSpace(probability.ModelName) ||
                probability.ModelName.Length > 120)
            {
                throw new InvalidOperationException("The classifier returned an invalid category result.");
            }

            if (!winners.TryGetValue(groupId, out var current) ||
                probability.Probability > current.Probability ||
                (probability.Probability == current.Probability &&
                 probability.CategoryId.CompareTo(current.CategoryId) < 0))
            {
                winners[groupId] = probability;
            }
        }

        return winners.Values.ToArray();
    }
}
