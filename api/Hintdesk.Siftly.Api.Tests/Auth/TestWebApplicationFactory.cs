using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Hintdesk.Siftly.Api.Tests.Auth;

public sealed class TestWebApplicationFactory : WebApplicationFactory<WeatherForecast>
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");
    private readonly bool _runBackgroundJobs;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly bool _useUtcReceivedAt;

    public TestWebApplicationFactory(
        bool runBackgroundJobs = false,
        Action<IServiceCollection>? configureServices = null,
        bool useUtcReceivedAt = false)
    {
        _runBackgroundJobs = runBackgroundJobs;
        _configureServices = configureServices;
        _useUtcReceivedAt = useUtcReceivedAt;
        Environment.SetEnvironmentVariable(
            "ConnectionStrings__DefaultConnection",
            "Server=unused;Database=Test;");
        _connection.Open();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            if (!_runBackgroundJobs)
            {
                foreach (var descriptor in services
                    .Where(service =>
                        service.ServiceType == typeof(IHostedService) &&
                        (service.ImplementationType == typeof(SyncJobWorker) ||
                         service.ImplementationType == typeof(QueuedJobLeaseWorker)))
                    .ToArray())
                {
                    services.Remove(descriptor);
                }
            }

            services.RemoveAll<DbContextOptions<ApplicationDbContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<ApplicationDbContext>>();
            services.RemoveAll<ApplicationDbContext>();
            services.AddDbContext<ApplicationDbContext>(ConfigureDatabase);

            if (_configureServices is not null)
            {
                services.RemoveAll<IImapMailboxClient>();
                services.RemoveAll<IEmailClassifier>();
                _configureServices(services);
            }

            services.AddAuthorization();
        });
    }

    public HttpClient CreateHttpsClient() =>
        CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
        });

    public async Task InitializeDatabaseAsync()
    {
        var optionsBuilder = new DbContextOptionsBuilder<ApplicationDbContext>();
        ConfigureDatabase(optionsBuilder);
        var options = optionsBuilder.Options;
        await using (var database = new ApplicationDbContext(options))
        {
            await database.Database.EnsureCreatedAsync();
        }

    }

    private void ConfigureDatabase(DbContextOptionsBuilder options)
    {
        options.UseSqlite(_connection);
        if (_useUtcReceivedAt)
        {
            options.ReplaceService<IModelCustomizer, UtcReceivedAtModelCustomizer>();
        }
    }

    private sealed class UtcReceivedAtModelCustomizer(ModelCustomizerDependencies dependencies)
        : ModelCustomizer(dependencies)
    {
        public override void Customize(ModelBuilder modelBuilder, DbContext context)
        {
            base.Customize(modelBuilder, context);
            modelBuilder.Entity<EmailMessage>().Property(email => email.ReceivedAt)
                .HasConversion(value => value.UtcTicks, value => new DateTimeOffset(value, TimeSpan.Zero));
        }
    }

    public async Task<Mailbox> CreateMailboxAsync(string name)
    {
        using var scope = Services.CreateScope();
        var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
        var mailbox = new Mailbox
        {
            Name = name,
            Host = "imap.example.test",
            Port = 993,
            Username = name,
        };
        database.Mailboxes.Add(mailbox);
        await database.SaveChangesAsync();
        return mailbox;
    }

    public void Authorize(HttpClient client, Guid mailboxId) =>
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue(
            "Bearer", Services.GetRequiredService<MailboxSessionTokens>().Issue(mailboxId));

    public async Task<string> GetAntiforgeryTokenAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/antiforgery");
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<AntiforgeryResponse>();
        return body?.RequestToken
            ?? throw new InvalidOperationException("The antiforgery response has no request token.");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing)
        {
            _connection.Dispose();
        }
    }

    private sealed record AntiforgeryResponse(string RequestToken);
}
