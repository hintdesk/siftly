using System.Net;
using System.Net.Http.Json;
using System.Net.Http.Headers;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Mail;

public sealed class PublicMailboxListTests
{
    [Fact]
    public async Task AnonymousVisitorsSeeMailboxNamesButNotConnectionDetails()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            database.Mailboxes.Add(new Mailbox
            {
                Name = "Work",
                Host = "imap.example.test",
                Username = "owner@example.test",
                Port = 993,
            });
            await database.SaveChangesAsync();
        }

        using var client = factory.CreateHttpsClient();
        var response = await client.GetAsync("/api/mailboxes/public");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await response.Content.ReadFromJsonAsync<JsonElement>();
        var mailbox = Assert.Single(body.EnumerateArray());
        Assert.Equal("Work", mailbox.GetProperty("name").GetString());
        Assert.True(mailbox.TryGetProperty("id", out _));
        Assert.False(mailbox.TryGetProperty("username", out _));
        Assert.False(mailbox.TryGetProperty("host", out _));
        Assert.False(mailbox.TryGetProperty("encryptedPassword", out _));
    }

    [Fact]
    public async Task AnonymousVisitorCanCreateMailboxWithoutPersistingItsPassword()
    {
        using var factory = new TestWebApplicationFactory(
            configureServices: services => services.AddSingleton<IImapMailboxClient, PasswordCheckingImap>());
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();
        var csrfToken = await factory.GetAntiforgeryTokenAsync(client);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrfToken);

        using var response = await client.PostAsJsonAsync("/api/mailboxes", new
        {
            name = "Work",
            host = "imap.example.test",
            port = 993,
            username = "owner@example.test",
            password = "correct",
            categoryGroupIds = Array.Empty<Guid>(),
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var responseBody = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("correct", responseBody, StringComparison.Ordinal);
        using var created = JsonDocument.Parse(responseBody);
        var mailboxId = created.RootElement.GetProperty("mailbox").GetProperty("id").GetGuid();
        var jobId = created.RootElement.GetProperty("initialJobId").GetGuid();
        var token = created.RootElement.GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));
        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/mailboxes/{mailboxId}")).StatusCode);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var job = await database.SyncJobs.AsNoTracking().SingleAsync(item => item.Id == jobId);
        Assert.Equal(mailboxId, job.MailboxId);
        Assert.Equal(SyncJobType.InitialImport, job.Type);
        Assert.Equal(SyncJobStatus.Queued, job.Status);
        await using var command = database.Database.GetDbConnection().CreateCommand();
        command.CommandText = "SELECT sql FROM sqlite_master WHERE type = 'table'";
        await using var reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            Assert.DoesNotContain("password", reader.GetString(0), StringComparison.OrdinalIgnoreCase);
        }
        await reader.DisposeAsync();
        command.CommandText = "SELECT * FROM \"SyncJobs\"";
        await using var jobs = await command.ExecuteReaderAsync();
        Assert.True(await jobs.ReadAsync());
        for (var index = 0; index < jobs.FieldCount; index++)
        {
            Assert.DoesNotContain("correct", Convert.ToString(jobs.GetValue(index)) ?? "", StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task CreationRejectsInvalidCredentialsAndDuplicateNames()
    {
        using var factory = new TestWebApplicationFactory(
            configureServices: services => services.AddSingleton<IImapMailboxClient, PasswordCheckingImap>());
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await factory.GetAntiforgeryTokenAsync(client));
        object Request(string name, string password) => new
        {
            name, host = "imap.example.test", port = 993, username = "mail@example.test",
            password, categoryGroupIds = Array.Empty<Guid>(),
        };
        using var invalid = await client.PostAsJsonAsync("/api/mailboxes", Request("Work", "incorrect"));
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        using var created = await client.PostAsJsonAsync("/api/mailboxes", Request("Work", "correct"));
        Assert.Equal(HttpStatusCode.Accepted, created.StatusCode);
        using var duplicate = await client.PostAsJsonAsync("/api/mailboxes", Request("work", "correct"));
        Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.Single(await scope.ServiceProvider.GetRequiredService<ApplicationDbContext>().Mailboxes.ToListAsync());
    }

    [Theory]
    [InlineData("correct", HttpStatusCode.OK)]
    [InlineData("incorrect", HttpStatusCode.Unauthorized)]
    public async Task UnlockRequiresValidImapCredentials(string password, HttpStatusCode expectedStatus)
    {
        using var factory = new TestWebApplicationFactory(
            configureServices: services => services.AddSingleton<IImapMailboxClient, PasswordCheckingImap>());
        await factory.InitializeDatabaseAsync();
        var mailbox = new Mailbox
        {
            Name = "Work",
            Host = "imap.example.test",
            Username = "owner@example.test",
            Port = 993,
        };
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            database.Mailboxes.Add(mailbox);
            await database.SaveChangesAsync();
        }

        using var client = factory.CreateHttpsClient();
        var csrfToken = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/api/mailboxes/{mailbox.Id}/unlock")
        {
            Content = JsonContent.Create(new { password }),
        };
        request.Headers.Add("X-CSRF-TOKEN", csrfToken);
        using var response = await client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.DoesNotContain(password, body, StringComparison.Ordinal);
        if (response.IsSuccessStatusCode)
        {
            using var json = JsonDocument.Parse(body);
            Assert.False(string.IsNullOrWhiteSpace(json.RootElement.GetProperty("token").GetString()));
            Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
        }
    }

    [Theory]
    [InlineData("invalid!")]
    [InlineData("")]
    public void InvalidMailboxSessionTokensAreRejected(string token)
    {
        var tokens = new MailboxSessionTokens(new EphemeralDataProtectionProvider());

        Assert.False(tokens.TryValidate(token, out _));
    }

    [Fact]
    public void SessionIssuedByOneReplicaCanBeValidatedByAnotherWithSharedKeyRing()
    {
        var path = $"siftly-keys-{Guid.NewGuid():N}";
        Directory.CreateDirectory(path);
        try
        {
            var firstProvider = DataProtectionProvider.Create(new DirectoryInfo(path),
                builder => builder.SetApplicationName("siftly-test"));
            var secondProvider = DataProtectionProvider.Create(new DirectoryInfo(path),
                builder => builder.SetApplicationName("siftly-test"));
            var first = new MailboxSessionTokens(firstProvider);
            var second = new MailboxSessionTokens(secondProvider);
            var mailboxId = Guid.NewGuid();

            var token = first.Issue(mailboxId);

            Assert.True(second.TryValidate(token, out var validatedMailboxId));
            Assert.Equal(mailboxId, validatedMailboxId);
        }
        finally
        {
            Directory.Delete(path, recursive: true);
        }
    }

    [Fact]
    public async Task WorkspaceRequiresSessionForThatMailbox()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var first = new Mailbox
        {
            Name = "First", Host = "imap.example.test",
            Username = "first@example.test", Port = 993,
        };
        var second = new Mailbox
        {
            Name = "Second", Host = "imap.example.test",
            Username = "second@example.test", Port = 993,
        };
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            database.Mailboxes.AddRange(first, second);
            await database.SaveChangesAsync();
        }

        using var client = factory.CreateHttpsClient();
        Assert.Equal(HttpStatusCode.Unauthorized,
            (await client.GetAsync($"/api/mailboxes/{first.Id}")).StatusCode);

        var tokens = factory.Services.GetRequiredService<MailboxSessionTokens>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tokens.Issue(first.Id));
        Assert.Equal(HttpStatusCode.OK,
            (await client.GetAsync($"/api/mailboxes/{first.Id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,
            (await client.GetAsync($"/api/mailboxes/{second.Id}")).StatusCode);
    }

    [Fact]
    public async Task DeletingMailboxInvalidatesItsExistingSession()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Work");
        using var client = factory.CreateHttpsClient();
        factory.Authorize(client, mailbox.Id);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", await factory.GetAntiforgeryTokenAsync(client));

        using var deleted = await client.DeleteAsync($"/api/mailboxes/{mailbox.Id}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var afterDelete = await client.GetAsync($"/api/mailboxes/{mailbox.Id}");
        Assert.Equal(HttpStatusCode.Unauthorized, afterDelete.StatusCode);
    }

    [Fact]
    public async Task RepeatedFailedUnlocksAreRateLimited()
    {
        using var factory = new TestWebApplicationFactory(
            configureServices: services => services.AddSingleton<IImapMailboxClient, PasswordCheckingImap>());
        await factory.InitializeDatabaseAsync();
        var mailbox = new Mailbox
        {
            Name = "Work", Host = "imap.example.test",
            Username = "owner@example.test", Port = 993,
        };
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            database.Mailboxes.Add(mailbox);
            await database.SaveChangesAsync();
        }

        using var client = factory.CreateHttpsClient();
        var csrfToken = await factory.GetAntiforgeryTokenAsync(client);
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrfToken);
        for (var attempt = 0; attempt < 10; attempt++)
        {
            using var response = await client.PostAsJsonAsync(
                $"/api/mailboxes/{mailbox.Id.ToString().ToUpperInvariant()}/unlock",
                new { password = "wrong" });
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        using var limited = await client.PostAsJsonAsync($"/api/mailboxes/{mailbox.Id}/unlock", new { password = "wrong" });
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    private sealed class PasswordCheckingImap : IImapMailboxClient
    {
        public Task TestConnectionAsync(ImapConnectionSettings connection, CancellationToken cancellationToken) =>
            connection.Password == "correct"
                ? Task.CompletedTask
                : throw new MailboxConnectionException("Invalid credentials.", new InvalidOperationException());

        public Task<ImapFetchResult> FetchLatestAsync(ImapConnectionSettings connection, int limit, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<ImapFetchResult> FetchNewAsync(ImapConnectionSettings connection, MailboxCursor cursor, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<long> FetchAllBatchesAsync(ImapConnectionSettings connection, int batchSize,
            Func<long, IReadOnlyList<ImapEmail>, CancellationToken, Task> processBatch, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
