namespace Hintdesk.Siftly.Api.Contracts;

public sealed record DecisionQuestion(
    string Type,
    string Instructions,
    IReadOnlyDictionary<string, string>? Criteria = null);

public sealed record DecisionAnswer(string? Type, double? Noul);

public sealed record DecisionResponse(
    string ModelName,
    IReadOnlyDictionary<string, DecisionAnswer> Answers);
