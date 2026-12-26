using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Mail;

public class MailboxControllerTests
{
    [Fact]
    public async Task InitialImportIsQueuedWithoutWaitingAndSecretIsNotReturned()
    {
        var fakeImap = new TestImapMailboxClient
        {
            BlockFetch = true,
            LatestResult = new ImapFetchResult(5, []),
        };
        using var factory = new TestWebApplicationFactory(
            runBackgroundJobs: true,
            configureServices: services =>
            {
                services.AddSingleton<IImapMailboxClient>(fakeImap);
                services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                    (_, _, _) => Task.FromResult<IReadOnlyList<CategoryProbability>>([])));
            });
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();
        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/mailboxes")
        {
            Content = JsonContent.Create(new
            {
                name = "Work",
                host = "imap.example.test",
                port = 993,
                username = "owner@example.test",
                password = "app-secret",
                categoryGroupIds = Array.Empty<Guid>(),
            }),
        };
        request.Headers.Add("X-CSRF-TOKEN", token);

        var response = await client.SendAsync(request).WaitAsync(TimeSpan.FromSeconds(5));
        var responseBody = await response.Content.ReadAsStringAsync();
        using var document = JsonDocument.Parse(responseBody);
        var mailboxId = document.RootElement.GetProperty("mailbox").GetProperty("id").GetGuid();
        var initialJobId = document.RootElement.GetProperty("initialJobId").GetGuid();
        await fakeImap.FetchStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var mailbox = await database.Mailboxes.AsNoTracking().SingleAsync(item => item.Id == mailboxId);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.DoesNotContain("app-secret", responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain("encryptedPassword", responseBody, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(993, fakeImap.TestedConnection?.Port);
        Assert.Equal("app-secret", fakeImap.TestedConnection?.Password);
        Assert.Equal("app-secret", fakeImap.FetchedConnection?.Password);
        Assert.NotEqual(Guid.Empty, initialJobId);
        client.Dispose();
        fakeImap.ReleaseFetch.TrySetResult();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        while (true)
        {
            var status = await database.SyncJobs.AsNoTracking()
                .Where(job => job.Id == initialJobId)
                .Select(job => job.Status)
                .SingleAsync(timeout.Token);
            if (status == SyncJobStatus.Succeeded)
            {
                break;
            }
            Assert.NotEqual(SyncJobStatus.Failed, status);
            await Task.Delay(50, timeout.Token);
        }
    }

    [Fact]
    public async Task CreateMailboxDefaultsSyncFromDateToOneWeekAgo()
    {
        using var factory = CreateFactory();
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();

        var response = await SendAsync(factory, client, HttpMethod.Post, "/api/mailboxes", MailboxBody("Work", null));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal(
            DateOnly.FromDateTime(DateTime.UtcNow).AddDays(-7).ToString("yyyy-MM-dd"),
            document.RootElement.GetProperty("mailbox").GetProperty("syncFromDate").GetString());
    }

    [Fact]
    public async Task CreateMailboxStoresSyncFromDate()
    {
        using var factory = CreateFactory();
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();

        var response = await SendAsync(factory, client, HttpMethod.Post, "/api/mailboxes", MailboxBody("Work", "2026-01-15"));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(new DateOnly(2026, 1, 15), (await database.Mailboxes.SingleAsync()).SyncFromDate);
    }

    [Fact]
    public async Task UpdateMailboxChangesSyncFromDate()
    {
        using var factory = CreateFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Work");
        using var client = factory.CreateHttpsClient();
        factory.Authorize(client, mailbox.Id);

        var response = await SendAsync(factory, client, HttpMethod.Put, $"/api/mailboxes/{mailbox.Id}", MailboxBody("Work", "2025-03-01"));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        var getResponse = await client.GetFromJsonAsync<JsonElement>($"/api/mailboxes/{mailbox.Id}");
        Assert.Equal("2025-03-01", getResponse.GetProperty("syncFromDate").GetString());
    }

    [Fact]
    public async Task UpdateWithoutSyncFromDateKeepsExisting()
    {
        using var factory = CreateFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Work");
        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var stored = await database.Mailboxes.SingleAsync();
            stored.SyncFromDate = new DateOnly(2024, 5, 6);
            await database.SaveChangesAsync();
        }
        using var client = factory.CreateHttpsClient();
        factory.Authorize(client, mailbox.Id);

        var response = await SendAsync(factory, client, HttpMethod.Put, $"/api/mailboxes/{mailbox.Id}", MailboxBody("Work", null));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var verify = factory.Services.CreateScope();
        var verifyDatabase = verify.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        Assert.Equal(new DateOnly(2024, 5, 6), (await verifyDatabase.Mailboxes.SingleAsync()).SyncFromDate);
    }

    [Fact]
    public async Task FutureSyncFromDateIsRejected()
    {
        using var factory = CreateFactory();
        await factory.InitializeDatabaseAsync();
        var mailbox = await factory.CreateMailboxAsync("Existing");
        using var client = factory.CreateHttpsClient();
        var tomorrow = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(1).ToString("yyyy-MM-dd");

        var create = await SendAsync(factory, client, HttpMethod.Post, "/api/mailboxes", MailboxBody("Work", tomorrow));
        factory.Authorize(client, mailbox.Id);
        var update = await SendAsync(factory, client, HttpMethod.Put, $"/api/mailboxes/{mailbox.Id}", MailboxBody("Existing", tomorrow));

        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, update.StatusCode);
    }

    private static TestWebApplicationFactory CreateFactory() =>
        new(configureServices: services =>
        {
            services.AddSingleton<IImapMailboxClient>(new TestImapMailboxClient());
            services.AddSingleton<IEmailClassifier>(new TestEmailClassifier(
                (_, _, _) => Task.FromResult<IReadOnlyList<CategoryProbability>>([])));
        });

    private static object MailboxBody(string name, string? syncFromDate) => new
    {
        name,
        host = "imap.example.test",
        port = 993,
        username = "owner@example.test",
        password = "app-secret",
        categoryGroupIds = Array.Empty<Guid>(),
        syncFromDate,
    };

    private static async Task<HttpResponseMessage> SendAsync(
        TestWebApplicationFactory factory, HttpClient client, HttpMethod method, string url, object body)
    {
        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(method, url) { Content = JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-TOKEN", token);
        return await client.SendAsync(request);
    }
}
