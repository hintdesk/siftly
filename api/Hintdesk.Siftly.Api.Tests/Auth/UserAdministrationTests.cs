using System.Net;
using System.Net.Http.Json;
using Hintdesk.Siftly.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Auth;

public class UserAdministrationTests
{
    [Fact]
    public async Task AdminCanCreateUserWithUserRole()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "admin-1");
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");

        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/users")
        {
            Content = JsonContent.Create(new
            {
                username = "new-user",
                displayName = "New user",
                password = "StrongPassword123!",
            }),
        };
        request.Headers.Add("X-CSRF-TOKEN", token);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var createdUser = await response.Content.ReadFromJsonAsync<CreatedUserResponse>();
        Assert.NotNull(createdUser);
        Assert.Equal("new-user", createdUser.Username);
        Assert.Equal("New user", createdUser.DisplayName);
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var user = await userManager.FindByNameAsync("new-user");
        Assert.NotNull(user);
        Assert.Null(user.Email);
        Assert.True(await userManager.CheckPasswordAsync(user, "StrongPassword123!"));
        Assert.True(await userManager.IsInRoleAsync(user, "User"));

        var users = await client.GetFromJsonAsync<List<CreatedUserResponse>>("/api/admin/users");
        Assert.NotNull(users);
        Assert.Contains(users, listed => listed.Username == "new-user");
    }

    [Fact]
    public async Task AdminCannotCreateDuplicateUsernameIgnoringCase()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        await factory.CreateUserAsync("existing@example.test", "StrongPassword123!", "User");
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", "admin-1");
        client.DefaultRequestHeaders.Add("X-Test-Role", "Admin");

        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/users")
        {
            Content = JsonContent.Create(new
            {
                username = "EXISTING@example.test",
                displayName = "Duplicate",
                password = "StrongPassword123!",
            }),
        };
        request.Headers.Add("X-CSRF-TOKEN", token);

        var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task CreatedUserCanSignInWithUsername()
    {
        using var factory = new TestWebApplicationFactory(useTestAuthentication: false);
        await factory.InitializeDatabaseAsync();
        await factory.CreateUserAsync("admin@example.test", "StrongPassword123!", "Admin");
        using var client = factory.CreateHttpsClient();

        async Task<HttpResponseMessage> PostAsync(string path, object? body)
        {
            var token = await factory.GetAntiforgeryTokenAsync(client);
            using var request = new HttpRequestMessage(HttpMethod.Post, path)
            {
                Content = JsonContent.Create(body),
            };
            request.Headers.Add("X-CSRF-TOKEN", token);
            return await client.SendAsync(request);
        }

        using var adminLogin = await PostAsync("/api/auth/login", new
        {
            username = "admin@example.test",
            password = "StrongPassword123!",
        });
        Assert.Equal(HttpStatusCode.OK, adminLogin.StatusCode);

        using var create = await PostAsync("/api/admin/users", new
        {
            username = "new-user",
            displayName = "New user",
            password = "StrongPassword123!",
        });
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);

        using var logout = await PostAsync("/api/auth/logout", null);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var userLogin = await PostAsync("/api/auth/login", new
        {
            username = "new-user",
            password = "StrongPassword123!",
        });
        Assert.Equal(HttpStatusCode.OK, userLogin.StatusCode);
        var signedInUser = await userLogin.Content.ReadFromJsonAsync<SignedInUserResponse>();
        Assert.NotNull(signedInUser);
        Assert.Equal("new-user", signedInUser.Username);
        Assert.Contains("User", signedInUser.Roles);
    }

    [Fact]
    public async Task UserCanChangeOwnPassword()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var user = await factory.CreateUserAsync("owner@example.test", "OldPassword123!", "User");
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", user.Id);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");

        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/change-password")
        {
            Content = JsonContent.Create(new
            {
                currentPassword = "OldPassword123!",
                newPassword = "NewPassword456!",
            }),
        };
        request.Headers.Add("X-CSRF-TOKEN", token);

        var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        using var scope = factory.Services.CreateScope();
        var userManager = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        var updatedUser = await userManager.FindByIdAsync(user.Id);
        Assert.NotNull(updatedUser);
        Assert.True(await userManager.CheckPasswordAsync(updatedUser, "NewPassword456!"));
    }

    private sealed record CreatedUserResponse(string Id, string Username, string DisplayName);
    private sealed record SignedInUserResponse(string Username, string[] Roles);
}
