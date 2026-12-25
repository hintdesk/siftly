using System.Text.Json;
using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public sealed class DecisionClassifier(IDecisionApiClient decisionClient) : IEmailClassifier
{
    private const int MaximumBatchSize = 100;
    private const int MaximumQuestionsPerRequest = 255;

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CategoryProbability>>> ClassifyBatchAsync(
        IReadOnlyList<EmailMessage> emails,
        IReadOnlyList<Category> categories,
        CancellationToken cancellationToken)
    {
        if (emails.Count > MaximumBatchSize)
        {
            throw new ArgumentOutOfRangeException(
                nameof(emails),
                $"A classification request cannot contain more than {MaximumBatchSize} emails.");
        }

        if (categories.Count == 0 || emails.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyList<CategoryProbability>>();
        }

        if (emails.Select(email => email.Id).Distinct().Count() != emails.Count)
        {
            throw new InvalidOperationException("A classification batch contains duplicate email IDs.");
        }

        var maximumEmailsPerRequest = MaximumQuestionsPerRequest / categories.Count;
        if (maximumEmailsPerRequest == 0)
        {
            throw new InvalidOperationException(
                $"Microsoft Decision supports at most {MaximumQuestionsPerRequest} categories per request.");
        }

        if (maximumEmailsPerRequest < emails.Count)
        {
            var combined = new Dictionary<Guid, IReadOnlyList<CategoryProbability>>();
            foreach (var requestBatch in emails.Chunk(maximumEmailsPerRequest))
            {
                var requestResult = await ClassifyRequestBatchAsync(
                    requestBatch,
                    categories,
                    cancellationToken);
                foreach (var item in requestResult)
                {
                    combined.Add(item.Key, item.Value);
                }
            }

            return combined;
        }

        return await ClassifyRequestBatchAsync(emails, categories, cancellationToken);
    }

    private async Task<IReadOnlyDictionary<Guid, IReadOnlyList<CategoryProbability>>> ClassifyRequestBatchAsync(
        IReadOnlyList<EmailMessage> emails,
        IReadOnlyList<Category> categories,
        CancellationToken cancellationToken)
    {
        var state = JsonSerializer.Serialize(new
        {
            emails = emails.Select(email => new
            {
                id = email.Id,
                sender = email.Sender,
                subject = email.Subject,
                receivedAt = email.ReceivedAt,
                body = email.TextBody,
            }),
        });
        var questions = new Dictionary<string, DecisionQuestion>(StringComparer.Ordinal);
        foreach (var email in emails)
        {
            foreach (var category in categories)
            {
                var criteria = new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["true"] = string.IsNullOrWhiteSpace(category.Description)
                        ? $"The email with id '{email.Id}' belongs to category '{category.Name}'."
                        : $"The email with id '{email.Id}' belongs to category '{category.Name}': {category.Description}",
                    ["false"] = $"The email with id '{email.Id}' does not belong to category '{category.Name}'.",
                };
                questions.Add(
                    QuestionName(email.Id, category.Id),
                    new DecisionQuestion(
                        "noul",
                        $"Does only the email with id '{email.Id}' belong to {category.Name}?",
                        criteria));
            }
        }

        var response = await decisionClient.EvaluateAsync(
            emails[0].MailboxId,
            state,
            questions,
            cancellationToken);
        if (string.IsNullOrWhiteSpace(response.ModelName) ||
            response.ModelName.Length > 120 ||
            response.Answers is null ||
            response.Answers.Count != questions.Count)
        {
            throw new InvalidOperationException("Microsoft Decision returned an invalid classification response.");
        }

        var results = new Dictionary<Guid, IReadOnlyList<CategoryProbability>>();
        foreach (var email in emails)
        {
            var probabilities = new List<CategoryProbability>(categories.Count);
            foreach (var category in categories)
            {
                var answerName = QuestionName(email.Id, category.Id);
                if (!response.Answers.TryGetValue(answerName, out var answer) ||
                    answer is null ||
                    answer.Type != "noul" ||
                    answer.Noul is not double probability ||
                    !double.IsFinite(probability) ||
                    probability is < 0 or > 1)
                {
                    throw new InvalidOperationException(
                        $"Microsoft Decision returned an invalid probability for email '{email.Id}' and category '{category.Id}'.");
                }

                probabilities.Add(new CategoryProbability(category.Id, probability, response.ModelName));
            }

            results.Add(email.Id, probabilities);
        }

        return results;
    }

    public async Task<IReadOnlyList<CategoryProbability>> ClassifyAsync(
        EmailMessage email,
        IReadOnlyList<Category> categories,
        CancellationToken cancellationToken)
    {
        var results = await ClassifyBatchAsync([email], categories, cancellationToken);
        return categories.Count == 0
            ? []
            : results[email.Id];
    }

    private static string QuestionName(Guid emailId, Guid categoryId) =>
        $"{emailId:D}::{categoryId:D}";
}
