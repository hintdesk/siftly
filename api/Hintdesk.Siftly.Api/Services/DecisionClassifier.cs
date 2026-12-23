using System.Text.Json;
using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public sealed class DecisionClassifier(IDecisionApiClient decisionClient) : IEmailClassifier
{
    public async Task<IReadOnlyList<CategoryProbability>> ClassifyAsync(
        EmailMessage email,
        IReadOnlyList<Category> categories,
        CancellationToken cancellationToken)
    {
        if (categories.Count == 0)
        {
            return [];
        }

        var state = JsonSerializer.Serialize(new
        {
            sender = email.Sender,
            subject = email.Subject,
            receivedAt = email.ReceivedAt,
            body = email.TextBody,
        });
        var questions = new Dictionary<string, DecisionQuestion>(StringComparer.Ordinal);
        foreach (var category in categories)
        {
            var name = category.Id.ToString("D");
            var criteria = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["true"] = string.IsNullOrWhiteSpace(category.Description)
                    ? $"The email belongs to the category '{category.Name}'."
                    : $"The email belongs to the category '{category.Name}': {category.Description}",
                ["false"] = $"The email does not belong to the category '{category.Name}'.",
            };
            questions.Add(
                name,
                new DecisionQuestion(
                    "noul",
                    $"Does this email belong to {category.Name}?",
                    criteria));
        }

        var response = await decisionClient.EvaluateAsync(email.MailboxId, state, questions, cancellationToken);
        if (string.IsNullOrWhiteSpace(response.ModelName) ||
            response.ModelName.Length > 120 ||
            response.Answers is null ||
            response.Answers.Count != categories.Count)
        {
            throw new InvalidOperationException("Microsoft Decision returned an invalid classification response.");
        }

        var results = new List<CategoryProbability>(categories.Count);
        foreach (var category in categories)
        {
            if (!response.Answers.TryGetValue(category.Id.ToString("D"), out var answer) ||
                answer is null ||
                answer.Type != "noul" ||
                answer.Noul is not double probability ||
                !double.IsFinite(probability) ||
                probability is < 0 or > 1)
            {
                throw new InvalidOperationException(
                    $"Microsoft Decision returned an invalid probability for category '{category.Id}'.");
            }

            results.Add(new CategoryProbability(category.Id, probability, response.ModelName));
        }

        return results;
    }
}
