using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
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
        var owner = await factory.CreateUserAsync("owner@example.test", "StrongPassword123!", "User");
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", owner.Id);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");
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
        var protector = scope.ServiceProvider.GetRequiredService<MailboxSecretProtector>();

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.DoesNotContain("app-secret", responseBody, StringComparison.Ordinal);
        Assert.DoesNotContain("encryptedPassword", responseBody, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual("app-secret", mailbox.EncryptedPassword);
        Assert.Equal("app-secret", protector.Unprotect(mailbox.EncryptedPassword));
        Assert.Equal(993, fakeImap.TestedConnection?.Port);
        Assert.NotEqual(Guid.Empty, initialJobId);
        fakeImap.ReleaseFetch.TrySetResult();
    }
}
