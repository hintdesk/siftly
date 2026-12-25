using System.Text.Json;
using System.Net;
using Hintdesk.Siftly.Api.Contracts;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Hintdesk.Siftly.Api.Tests.Mail;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Classification;

public sealed class DecisionClassifierTests
{
    [Fact]
    public async Task ClassificationUsesMailboxOwnersSettingsAndNeverFallsBackToSharedCredentials()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var first = await factory.CreateUserAsync("first@example.test", "StrongPassword123!", "User");
        var second = await factory.CreateUserAsync("second@example.test", "StrongPassword123!", "User");
        var unconfigured = await factory.CreateUserAsync("third@example.test", "StrongPassword123!", "User");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<FoundrySecretProtector>();
        var firstStored = await database.Users.FindAsync(first.Id);
        var secondStored = await database.Users.FindAsync(second.Id);
        firstStored!.FoundryEndpoint = "https://first.services.ai.azure.com";
        firstStored.FoundryDeploymentName = "first-model";
        firstStored.FoundryEncryptedApiKey = protector.Protect("first-key");
        secondStored!.FoundryEndpoint = "https://second.services.ai.azure.com";
        secondStored.FoundryDeploymentName = "second-model";
        secondStored.FoundryEncryptedApiKey = protector.Protect("second-key");
        var firstMailbox = new Mailbox { OwnerUserId = first.Id, Name = "First", Host = "imap.example.test", Username = "first", EncryptedPassword = "encrypted" };
        var secondMailbox = new Mailbox { OwnerUserId = second.Id, Name = "Second", Host = "imap.example.test", Username = "second", EncryptedPassword = "encrypted" };
        var thirdMailbox = new Mailbox { OwnerUserId = unconfigured.Id, Name = "Third", Host = "imap.example.test", Username = "third", EncryptedPassword = "encrypted" };
        database.Mailboxes.AddRange(firstMailbox, secondMailbox, thirdMailbox);
        await database.SaveChangesAsync();

        var requests = new List<(string Host, string Key, string Model)>();
        var category = new Category { Name = "Billing" };
        var handler = new CapturingHttpMessageHandler(async (request, cancellationToken) =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            requests.Add((request.RequestUri!.Host, request.Headers.GetValues("api-key").Single(),
                body.RootElement.GetProperty("model").GetString()!));
            var questionName = body.RootElement.GetProperty("questions")
                .EnumerateObject()
                .Single()
                .Name;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(new
                {
                    model = "Microsoft-Decision-1.1",
                    answers = new Dictionary<string, object>
                    {
                        [questionName] = new { type = "noul", noul = 0.75 },
                    },
                })),
            };
        });
        using var httpClient = new HttpClient(handler);
        var classifier = new DecisionClassifier(new DecisionApiClient(httpClient, database, protector));
        await classifier.ClassifyAsync(new EmailMessage { MailboxId = firstMailbox.Id }, [category], CancellationToken.None);
        await classifier.ClassifyAsync(new EmailMessage { MailboxId = secondMailbox.Id }, [category], CancellationToken.None);
        await Assert.ThrowsAsync<FoundryConfigurationMissingException>(() =>
            classifier.ClassifyAsync(new EmailMessage { MailboxId = thirdMailbox.Id }, [category], CancellationToken.None));

        Assert.Equal(
            [("first.services.ai.azure.com", "first-key", "first-model"),
             ("second.services.ai.azure.com", "second-key", "second-model")],
            requests);
    }

    [Fact]
    public async Task DecisionApiClientUsesFoundrySystemOneWireContract()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<FoundrySecretProtector>();
        var stored = await database.Users.FindAsync(owner.Id);
        stored!.FoundryEndpoint = "https://foundry.services.ai.azure.com/api/projects/my-project";
        stored.FoundryDeploymentName = "deployment-42";
        stored.FoundryEncryptedApiKey = protector.Protect("secret-key");
        var mailbox = new Mailbox
        {
            OwnerUserId = owner.Id,
            Name = "Inbox",
            Host = "imap.example.test",
            Username = "owner",
            EncryptedPassword = "encrypted",
        };
        database.Mailboxes.Add(mailbox);
        await database.SaveChangesAsync();
        var questionId = Guid.NewGuid().ToString("D");
        var handler = new CapturingHttpMessageHandler(async (request, cancellationToken) =>
        {
            Assert.Equal(
                "https://foundry.services.ai.azure.com/providers/microsoft/v1/systemone",
                request.RequestUri?.AbsoluteUri);
            Assert.Equal("secret-key", request.Headers.GetValues("api-key").Single());
            using var requestBody = JsonDocument.Parse(
                await request.Content!.ReadAsStringAsync(cancellationToken));
            var root = requestBody.RootElement;
            Assert.Equal("deployment-42", root.GetProperty("model").GetString());
            Assert.Equal("{\"subject\":\"Hello\"}", root.GetProperty("state").GetString());
            var question = root.GetProperty("questions").GetProperty(questionId);
            Assert.Equal("noul", question.GetProperty("type").GetString());
            Assert.Equal("Does this email belong to Billing?", question.GetProperty("instructions").GetString());
            Assert.Equal("Belongs to Billing", question.GetProperty("criteria").GetProperty("true").GetString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    JsonSerializer.Serialize(new
                    {
                        model = "Microsoft-Decision-1.1",
                        answers = new Dictionary<string, object>
                        {
                            [questionId] = new { type = "noul", noul = 0.75 },
                        },
                    })),
            };
        });
        using var httpClient = new HttpClient(handler);
        var client = new DecisionApiClient(httpClient, database, protector);
        var questions = new Dictionary<string, DecisionQuestion>
        {
            [questionId] = new(
                "noul",
                "Does this email belong to Billing?",
                new Dictionary<string, string> { ["true"] = "Belongs to Billing" }),
        };

        var result = await client.EvaluateAsync(
            mailbox.Id,
            "{\"subject\":\"Hello\"}",
            questions,
            CancellationToken.None);

        Assert.Equal("Microsoft-Decision-1.1", result.ModelName);
        Assert.Equal(0.75, result.Answers[questionId].Noul);
    }

    [Fact]
    public async Task CreatesOneNoulQuestionForEachCategory()
    {
        var client = new CapturingDecisionApiClient();
        var classifier = new DecisionClassifier(client);
        var categories = new[]
        {
            new Category { Name = "Billing", Description = "Payments and refunds" },
            new Category { Name = "Technical", Description = "Errors and outages" },
        };
        var email = new EmailMessage
        {
            Sender = "person@example.test",
            Subject = "Checkout failed",
            TextBody = "The payment page returned an error.",
        };

        await classifier.ClassifyAsync(email, categories, CancellationToken.None);

        Assert.Equal(2, client.Questions!.Count);
        Assert.All(categories, category =>
        {
            var question = client.Questions[$"{email.Id:D}::{category.Id:D}"];
            Assert.Equal("noul", question.Type);
            Assert.Contains(category.Name, question.Instructions, StringComparison.Ordinal);
            Assert.Contains(category.Description!, question.Criteria!["true"], StringComparison.Ordinal);
        });
        using var state = JsonDocument.Parse(client.State!);
        var serializedEmail = state.RootElement.GetProperty("emails")[0];
        Assert.Equal(email.Sender, serializedEmail.GetProperty("sender").GetString());
        Assert.Equal(email.Subject, serializedEmail.GetProperty("subject").GetString());
        Assert.Equal(email.TextBody, serializedEmail.GetProperty("body").GetString());
    }

    [Fact]
    public async Task ClassifiesAllEmailCategoryPairsInOneDecisionRequest()
    {
        var client = new CapturingDecisionApiClient();
        var classifier = new DecisionClassifier(client);
        var categories = Enumerable.Range(1, 3)
            .Select(index => new Category { Name = $"Category {index}" })
            .ToArray();
        var emails = Enumerable.Range(1, 10)
            .Select(index => new EmailMessage
            {
                Id = Guid.NewGuid(),
                Sender = $"sender-{index}@example.test",
                Subject = $"Subject {index}",
                TextBody = $"Body {index}",
            })
            .ToArray();

        var result = await classifier.ClassifyBatchAsync(
            emails,
            categories,
            CancellationToken.None);

        Assert.Equal(30, client.Questions!.Count);
        using var state = JsonDocument.Parse(client.State!);
        Assert.Equal(10, state.RootElement.GetProperty("emails").GetArrayLength());
        Assert.Equal(10, result.Count);
        Assert.All(result.Values, probabilities => Assert.Equal(3, probabilities.Count));
    }

    [Fact]
    public async Task SplitsHundredEmailBatchToStayWithinDecisionQuestionLimit()
    {
        var client = new CapturingDecisionApiClient();
        var classifier = new DecisionClassifier(client);
        var categories = Enumerable.Range(1, 3)
            .Select(index => new Category { Name = $"Category {index}" })
            .ToArray();
        var emails = Enumerable.Range(1, 100)
            .Select(index => new EmailMessage { Id = Guid.NewGuid(), Subject = $"Subject {index}" })
            .ToArray();

        var result = await classifier.ClassifyBatchAsync(
            emails,
            categories,
            CancellationToken.None);

        Assert.Equal([85, 15], client.StateBatchSizes);
        Assert.Equal(100, result.Count);
    }

    [Fact]
    public async Task AppliesStrictGreaterThanThresholdForEachCategory()
    {
        var decisionClient = new CapturingDecisionApiClient(questions =>
            new DecisionResponse(
                "microsoft-decision-1.1",
                questions.ToDictionary(
                    pair => pair.Key,
                    pair => new DecisionAnswer(
                        "noul",
                        pair.Value.Instructions.Contains("Billing", StringComparison.Ordinal)
                            ? 0.5
                            : 0.50001))));
        var fakeImap = new TestImapMailboxClient
        {
            LatestResult = new ImapFetchResult(
                7,
                [new ImapEmail(
                    1,
                    "message-1",
                    "person@example.test",
                    "Checkout failed",
                    DateTimeOffset.UtcNow,
                    "The payment page returned an error.")]),
        };
        using var factory = new TestWebApplicationFactory(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(fakeImap);
            services.AddSingleton<IEmailClassifier>(new DecisionClassifier(decisionClient));
        });
        await factory.InitializeDatabaseAsync();
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        var (mailboxId, aboveThresholdCategoryId) =
            await CreateMailboxWithCategoriesAsync(factory, owner.Id);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var jobId = await scope.ServiceProvider.GetRequiredService<IJobQueue>().EnqueueAsync(
            mailboxId,
            owner.Id,
            SyncJobType.InitialImport,
            CancellationToken.None);
        var job = await database.SyncJobs.SingleAsync(item => item.Id == jobId);

        await scope.ServiceProvider.GetRequiredService<EmailSyncProcessor>()
            .ProcessAsync(job, (_, _, _) => Task.CompletedTask, CancellationToken.None);

        var labels = await database.EmailLabels.AsNoTracking().ToArrayAsync();
        Assert.Single(labels);
        Assert.Equal(aboveThresholdCategoryId, labels[0].CategoryId);
        Assert.True(labels[0].Probability > 0.5m);
    }

    [Fact]
    public async Task RejectsMissingCategoryProbability()
    {
        var category = new Category { Name = "Billing" };
        var client = new CapturingDecisionApiClient(_ =>
            new DecisionResponse("microsoft-decision-1.1", new Dictionary<string, DecisionAnswer>()));
        var classifier = new DecisionClassifier(client);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            classifier.ClassifyAsync(
                new EmailMessage { Subject = "Question", TextBody = "Body" },
                [category],
                CancellationToken.None));
    }

    [Fact]
    public async Task RejectsMalformedCategoryProbability()
    {
        var category = new Category { Name = "Billing" };
        var client = new CapturingDecisionApiClient(questions =>
            new DecisionResponse(
                "microsoft-decision-1.1",
                questions.Keys.ToDictionary(
                    key => key,
                    _ => new DecisionAnswer("noul", 1.1))));
        var classifier = new DecisionClassifier(client);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            classifier.ClassifyAsync(
                new EmailMessage { Subject = "Question", TextBody = "Body" },
                [category],
                CancellationToken.None));
    }

    private static async Task<(Guid MailboxId, Guid AboveThresholdCategoryId)> CreateMailboxWithCategoriesAsync(
        TestWebApplicationFactory factory,
        string ownerUserId)
    {
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var protector = scope.ServiceProvider.GetRequiredService<MailboxSecretProtector>();
        var group = new CategoryGroup { OwnerUserId = ownerUserId, Name = "Support" };
        var belowThreshold = new Category { Name = "Billing", CategoryGroup = group };
        var aboveThreshold = new Category { Name = "Technical", CategoryGroup = group };
        var mailbox = new Mailbox
        {
            OwnerUserId = ownerUserId,
            Name = "Inbox",
            Host = "imap.example.test",
            Port = 993,
            Username = ownerUserId,
            EncryptedPassword = protector.Protect("app-secret"),
        };
        mailbox.GroupAssignments.Add(new MailboxGroupAssignment
        {
            Mailbox = mailbox,
            CategoryGroup = group,
        });
        database.AddRange(group, belowThreshold, aboveThreshold, mailbox);
        await database.SaveChangesAsync();
        return (mailbox.Id, aboveThreshold.Id);
    }

    private sealed class CapturingDecisionApiClient(
        Func<IReadOnlyDictionary<string, DecisionQuestion>, DecisionResponse>? createResponse = null)
        : IDecisionApiClient
    {
        public string? State { get; private set; }
        public IReadOnlyDictionary<string, DecisionQuestion>? Questions { get; private set; }
        public List<int> StateBatchSizes { get; } = [];

        public Task<DecisionResponse> TestConnectionAsync(
            string endpoint,
            string deploymentName,
            string apiKey,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new DecisionResponse(
                "microsoft-decision-1.1",
                new Dictionary<string, DecisionAnswer>()));
        }

        public Task<DecisionResponse> EvaluateAsync(
            Guid mailboxId,
            string state,
            IReadOnlyDictionary<string, DecisionQuestion> questions,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            State = state;
            Questions = questions;
            using var stateDocument = JsonDocument.Parse(state);
            var batchSize = stateDocument.RootElement.TryGetProperty("emails", out var emails)
                ? emails.GetArrayLength()
                : 1;
            StateBatchSizes.Add(batchSize);
            var response = createResponse?.Invoke(questions)
                ?? new DecisionResponse(
                    "microsoft-decision-1.1",
                    questions.Keys.ToDictionary(
                        key => key,
                        _ => new DecisionAnswer("noul", 0.8)));
            return Task.FromResult(response);
        }

    }

    private sealed class CapturingHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }
}
