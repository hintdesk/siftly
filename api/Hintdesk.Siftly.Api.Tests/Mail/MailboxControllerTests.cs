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
}
