using Hintdesk.Siftly.Api.Contracts;

namespace Hintdesk.Siftly.Api.Services;

public interface IDecisionApiClient
{
    Task<DecisionResponse> EvaluateAsync(
        Guid mailboxId,
        string state,
        IReadOnlyDictionary<string, DecisionQuestion> questions,
        CancellationToken cancellationToken);
}
