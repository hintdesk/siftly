using Hintdesk.Siftly.Api.Models;

namespace Hintdesk.Siftly.Api.Services;

public sealed record CategoryProbability(Guid CategoryId, double Probability, string ModelName);

public interface IEmailClassifier
{
    Task<IReadOnlyList<CategoryProbability>> ClassifyAsync(
        EmailMessage email,
        IReadOnlyList<Category> categories,
        CancellationToken cancellationToken);
}
