using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Services;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews(options =>
    options.Filters.Add(new AutoValidateAntiforgeryTokenAttribute()));
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException("ConnectionStrings:DefaultConnection is required.");
builder.Services.AddDbContext<ApplicationDbContext>(options =>
    options.UseNpgsql(connectionString));
builder.Services.AddAuthentication(MailboxAuthenticationHandler.SchemeName)
    .AddScheme<AuthenticationSchemeOptions, MailboxAuthenticationHandler>(
        MailboxAuthenticationHandler.SchemeName, _ => { });
builder.Services.AddAuthorization();
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.None;
});
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("mailbox-unlock", context =>
    {
        var mailboxId = Guid.Parse(context.Request.RouteValues["mailboxId"]!.ToString()!);
        return RateLimitPartition.GetFixedWindowLimiter(
            $"{context.Connection.RemoteIpAddress}:{mailboxId:D}",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            });
    });
    options.AddPolicy("mailbox-create", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 10,
                Window = TimeSpan.FromMinutes(1),
                QueueLimit = 0,
            }));
});
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<CurrentMailbox>();
builder.Services.AddScoped<CategoryGroupService>();
builder.Services.AddScoped<DashboardService>();
var dataProtection = builder.Services.AddDataProtection()
    .SetApplicationName("Hintdesk.Siftly");
var keyRingPath = builder.Configuration["DataProtection:KeyRingPath"];
if (!string.IsNullOrWhiteSpace(keyRingPath))
{
    dataProtection.PersistKeysToFileSystem(new DirectoryInfo(keyRingPath));
}
builder.Services.AddSingleton<MailboxSessionTokens>();
builder.Services.AddSingleton<TransientJobCredentials>();
builder.Services.AddSingleton<FoundrySecretProtector>();
builder.Services.AddScoped<IImapMailboxClient, MailKitImapMailboxClient>();
builder.Services.AddHttpClient<IDecisionApiClient, DecisionApiClient>(client =>
    client.Timeout = TimeSpan.FromSeconds(60))
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddScoped<IEmailClassifier, DecisionClassifier>();
builder.Services.AddScoped<EmailSyncProcessor>();
builder.Services.AddScoped<ResyncProcessor>();
builder.Services.AddScoped<ISyncJobHandler, InitialImportJobHandler>();
builder.Services.AddScoped<ISyncJobHandler, SyncJobHandler>();
builder.Services.AddScoped<ISyncJobHandler, ResyncAllJobHandler>();
builder.Services.AddScoped<IJobQueue, SqlJobQueue>();
builder.Services.AddHostedService<SyncJobWorker>();
builder.Services.AddHostedService<QueuedJobLeaseWorker>();
builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins(builder.Configuration["Frontend:Origin"] ?? "http://localhost:4200")
            .AllowCredentials()
            .WithExposedHeaders("X-Mailbox-Token")
            .AllowAnyHeader()
            .AllowAnyMethod());
});
builder.Services.AddOpenApi();

var app = builder.Build();

await using (var scope = app.Services.CreateAsyncScope())
{
    await DatabaseInitializer.InitializeAsync(scope.ServiceProvider.GetRequiredService<ApplicationDbContext>());
}

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors("Frontend");
app.UseRateLimiter();
app.UseAuthentication();
app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true &&
        Guid.TryParse(context.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value, out var mailboxId))
    {
        context.Response.OnStarting(() =>
        {
            if (context.Response.StatusCode < 400)
            {
                var tokens = context.RequestServices.GetRequiredService<MailboxSessionTokens>();
                context.Response.Headers["X-Mailbox-Token"] = tokens.Issue(mailboxId);
                context.Response.Headers.CacheControl = "no-store";
            }
            return Task.CompletedTask;
        });
    }
    await next();
});
app.UseAuthorization();
app.MapControllers();

app.Run();

public partial class Program { }
