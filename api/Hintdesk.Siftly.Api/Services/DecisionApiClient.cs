using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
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
    private static readonly JsonSerializerOptions JsonOptions = JsonSerializerOptions.Web;

    public Task<DecisionResponse> TestConnectionAsync(
        string endpoint,
        string deploymentName,
        string apiKey,
        CancellationToken cancellationToken)
    {
        var questions = new Dictionary<string, DecisionQuestion>(StringComparer.Ordinal)
        {
            ["connection-test"] = new(
                "noul",
                "Can the configured Azure Foundry deployment return a decision?",
                new Dictionary<string, string>(StringComparer.Ordinal)
                {
                    ["true"] = "The deployment is reachable and returned a valid response.",
                    ["false"] = "The deployment could not return a valid response.",
                }),
        };
        return EvaluateAsync(endpoint, deploymentName, apiKey, "{}", questions, cancellationToken);
    }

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
        return await EvaluateAsync(
            settings.FoundryEndpoint,
            settings.FoundryDeploymentName,
            apiKey,
            state,
            questions,
            cancellationToken);
    }

    private async Task<DecisionResponse> EvaluateAsync(
        string endpoint,
        string deploymentName,
        string apiKey,
        string state,
        IReadOnlyDictionary<string, DecisionQuestion> questions,
        CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(
            HttpMethod.Post,
            FoundryEndpoint.BuildSystemOneUri(endpoint));
        request.Headers.Add("api-key", apiKey);
        request.Headers.Accept.ParseAdd("application/json");
        var payload = JsonSerializer.Serialize(
            new DecisionApiRequest(deploymentName, state, questions),
            JsonOptions);
        request.Content = new ByteArrayContent(Encoding.UTF8.GetBytes(payload));
        request.Content.Headers.ContentType =
            new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");

        using var response = await httpClient.SendAsync(request, cancellationToken);
        if (!response.IsSuccessStatusCode)
        {
            var responseBody = await response.Content.ReadAsStringAsync(cancellationToken);
            throw new HttpRequestException(
                $"Microsoft Decision returned HTTP {(int)response.StatusCode}. {responseBody}",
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
