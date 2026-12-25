using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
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
    private readonly bool _useTestAuthentication;
    private readonly bool _runBackgroundJobs;
    private readonly Action<IServiceCollection>? _configureServices;
    private readonly bool _useUtcReceivedAt;

    public TestWebApplicationFactory(
        bool useTestAuthentication = true,
        bool runBackgroundJobs = false,
        Action<IServiceCollection>? configureServices = null,
        bool useUtcReceivedAt = false)
    {
        _useTestAuthentication = useTestAuthentication;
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
                        service.ImplementationType == typeof(SyncJobWorker))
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

            if (_useTestAuthentication)
            {
                services.AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = TestAuthHandler.SchemeName;
                    options.DefaultChallengeScheme = TestAuthHandler.SchemeName;
                    options.DefaultScheme = TestAuthHandler.SchemeName;
                }).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(
                    TestAuthHandler.SchemeName,
                    _ => { });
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

        using var scope = Services.CreateScope();
        var roleManager = scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in new[] { "Admin", "User" })
        {
            if (!await roleManager.RoleExistsAsync(role))
            {
                var result = await roleManager.CreateAsync(new IdentityRole(role));
                if (!result.Succeeded)
                {
                    throw new InvalidOperationException($"Could not create test role '{role}'.");
                }
            }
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

    public async Task<ApplicationUser> CreateUserAsync(string email, string password, string role)
    {
        using var scope = Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser { UserName = email, Email = email, DisplayName = email };
        var createResult = await userManager.CreateAsync(user, password);
        if (!createResult.Succeeded)
        {
            throw new InvalidOperationException("Could not create the test user.");
        }

        var roleResult = await userManager.AddToRoleAsync(user, role);
        if (!roleResult.Succeeded)
        {
            throw new InvalidOperationException("Could not assign the test user's role.");
        }

        return user;
    }

    public async Task<string> GetAntiforgeryTokenAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/auth/antiforgery");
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
