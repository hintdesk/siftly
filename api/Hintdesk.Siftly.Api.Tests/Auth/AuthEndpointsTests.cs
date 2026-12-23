using System.Net;
using System.Net.Http.Json;
using Hintdesk.Siftly.Api.Models;
using Hintdesk.Siftly.Api.Services;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Auth;

public class AuthEndpointsTests
{
    [Fact]
    public async Task LoginEstablishesAnAuthenticatedSession()
    {
        using var factory = new TestWebApplicationFactory(useTestAuthentication: false);
        await factory.InitializeDatabaseAsync();
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = new ApplicationUser
        {
            UserName = "owner",
            Email = "owner@example.test",
            EmailConfirmed = true,
            DisplayName = "Owner",
        };
        var createResult = await userManager.CreateAsync(user, "StrongPassword123!");
        Assert.True(createResult.Succeeded);
        var roleResult = await userManager.AddToRoleAsync(user, "User");
        Assert.True(roleResult.Succeeded);
        using var client = factory.CreateHttpsClient();

        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new
            {
                username = "owner",
                password = "StrongPassword123!",
            }),
        };
        request.Headers.Add("X-CSRF-TOKEN", token);

        var loginResponse = await client.SendAsync(request);
        var currentUserResponse = await client.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        var sessionCookie = Assert.Single(
            loginResponse.Headers.GetValues("Set-Cookie"),
            value => value.Contains("Identity.Application", StringComparison.Ordinal));
        Assert.Contains("httponly", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", sessionCookie, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(HttpStatusCode.OK, currentUserResponse.StatusCode);
    }

    [Fact]
    public async Task InitialAdminSeederCreatesAdminAndRequiredRoles()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["InitialAdmin:Username"] = "admin",
                ["InitialAdmin:Password"] = "StrongPassword123!",
            })
            .Build();

        await InitialAdminSeeder.SeedAsync(factory.Services, configuration);

        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByNameAsync("admin");
        Assert.NotNull(user);
        Assert.Null(user.Email);
        Assert.True(await userManager.IsInRoleAsync(user, "Admin"));
        Assert.True(await scope.ServiceProvider.GetRequiredService<RoleManager<IdentityRole>>()
            .RoleExistsAsync("User"));
    }

    [Fact]
    public async Task InitialAdminSeederRemovesUserRoleFromExistingAccount()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        await factory.CreateUserAsync("admin@example.test", "StrongPassword123!", "User");
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["InitialAdmin:Email"] = "admin@example.test",
                ["InitialAdmin:Password"] = "StrongPassword123!",
            })
            .Build();

        await InitialAdminSeeder.SeedAsync(factory.Services, configuration);

        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByEmailAsync("admin@example.test");
        Assert.NotNull(user);
        Assert.True(await userManager.IsInRoleAsync(user, "Admin"));
        Assert.False(await userManager.IsInRoleAsync(user, "User"));
    }
}
