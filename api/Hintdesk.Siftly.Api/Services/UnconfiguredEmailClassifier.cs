using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public sealed class UnconfiguredEmailClassifier : IEmailClassifier
{
    public Task<IReadOnlyDictionary<Guid, IReadOnlyList<CategoryProbability>>> ClassifyBatchAsync(
        IReadOnlyList<EmailMessage> emails,
        IReadOnlyList<Category> categories,
        CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The Microsoft Decision classifier is not configured.");

    public Task<IReadOnlyList<CategoryProbability>> ClassifyAsync(
        EmailMessage email,
        IReadOnlyList<Category> categories,
        CancellationToken cancellationToken) =>
        throw new InvalidOperationException("The Microsoft Decision classifier is not configured.");
}
