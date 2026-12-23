using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Data;
using Microsoft.EntityFrameworkCore;

namespace Hintdesk.Siftly.Api.Services;

public sealed class DecisionApiClient(
    HttpClient httpClient,
    ApplicationDbContext database,
    FoundrySecretProtector protector)
    : IDecisionApiClient
{
    private const string DecisionPath = "/providers/microsoft/v1/systemone";

    public async Task<DecisionResponse> EvaluateAsync(
        Guid mailboxId,
        string state,
        IReadOnlyDictionary<string, DecisionQuestion> questions,
        CancellationToken cancellationToken)
    {
        var settings = await database.Mailboxes
            .Where(mailbox => mailbox.Id == mailboxId)
            .Select(mailbox => new
            {
                mailbox.Owner.FoundryEndpoint,
                mailbox.Owner.FoundryDeploymentName,
                mailbox.Owner.FoundryEncryptedApiKey,
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (settings is null ||
            string.IsNullOrWhiteSpace(settings.FoundryEndpoint) ||
            !FoundryEndpoint.IsValid(settings.FoundryEndpoint) ||
            string.IsNullOrWhiteSpace(settings.FoundryDeploymentName) ||
            string.IsNullOrWhiteSpace(settings.FoundryEncryptedApiKey))
        {
            throw new FoundryConfigurationMissingException();
        }

        var apiKey = protector.Unprotect(settings.FoundryEncryptedApiKey);

        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            new Uri(settings.FoundryEndpoint.TrimEnd('/') + DecisionPath));
        request.Headers.Add("api-key", apiKey);
        request.Headers.Accept.ParseAdd("application/json");
        request.Content = JsonContent.Create(
            new DecisionApiRequest(settings.FoundryDeploymentName, state, questions));

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"Microsoft Decision returned HTTP {(int)response.StatusCode}.",
                inner: null,
                response.StatusCode);
        }

        var body = await response.Content.ReadFromJsonAsync<DecisionApiResponse>(
            cancellationToken: cancellationToken)
            ?? throw new InvalidOperationException("Microsoft Decision returned an empty response.");

        if (string.IsNullOrWhiteSpace(body.Model) ||
            body.Model.Length > 120 ||
            body.Answers is null)
        {
            throw new InvalidOperationException("Microsoft Decision returned an invalid response.");
        }

        var answers = new Dictionary<string, DecisionAnswer>(StringComparer.Ordinal);
        foreach (var (name, answer) in body.Answers)
        {
            if (string.IsNullOrWhiteSpace(name) || answer is null)
            {
                throw new InvalidOperationException("Microsoft Decision returned an invalid answer.");
            }

            answers.Add(name, new DecisionAnswer(answer.Type, answer.Noul));
        }

        return new DecisionResponse(body.Model, answers);
    }

    private sealed record DecisionApiRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("state")] string State,
        [property: JsonPropertyName("questions")]
        IReadOnlyDictionary<string, DecisionQuestion> Questions);

    private sealed class DecisionApiResponse
    {
        [JsonPropertyName("model")]
        public string? Model { get; init; }

        [JsonPropertyName("answers")]
        public Dictionary<string, DecisionApiAnswer?>? Answers { get; init; }
    }

    private sealed class DecisionApiAnswer
    {
        [JsonPropertyName("type")]
        public string? Type { get; init; }

        [JsonPropertyName("noul")]
        public double? Noul { get; init; }
    }
}
