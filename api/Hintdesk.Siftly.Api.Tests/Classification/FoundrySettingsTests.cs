using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Hintdesk.Siftly.Api.Data;
using Hintdesk.Siftly.Api.Tests.Auth;
using Microsoft.Extensions.DependencyInjection;

namespace Hintdesk.Siftly.Api.Tests.Classification;

public sealed class FoundrySettingsTests
{
    [Fact]
    public async Task SettingsArePrivateEncryptedAndKeyCanBeRetained()
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var first = await factory.CreateUserAsync("first@example.test", "StrongPassword123!", "User");
        var second = await factory.CreateUserAsync("second@example.test", "StrongPassword123!", "User");
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", first.Id);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");

        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var save = new HttpRequestMessage(HttpMethod.Put, "/api/foundry-settings")
        {
            Content = JsonContent.Create(new
            {
                endpoint = "https://first.services.ai.azure.com",
                deploymentName = "decision",
                apiKey = "test-key-not-for-production",
            }),
        };
        save.Headers.Add("X-CSRF-TOKEN", token);
        using var saved = await client.SendAsync(save);
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        var responseBody = await saved.Content.ReadAsStringAsync();
        Assert.DoesNotContain("test-key-not-for-production", responseBody);
        using var settings = JsonDocument.Parse(responseBody);
        Assert.True(settings.RootElement.GetProperty("hasApiKey").GetBoolean());
        Assert.Equal("https://first.services.ai.azure.com", settings.RootElement.GetProperty("endpoint").GetString());
        var readBody = await client.GetStringAsync("/api/foundry-settings");
        Assert.DoesNotContain("test-key-not-for-production", readBody);

        using (var scope = factory.Services.CreateScope())
        {
            var database = scope.ServiceProvider.GetRequiredService<ApplicationDbContext>();
            var stored = await database.Users.FindAsync(first.Id);
            Assert.NotNull(stored);
            var encrypted = database.Entry(stored).Property<string>("FoundryEncryptedApiKey").CurrentValue;
            Assert.False(string.IsNullOrWhiteSpace(encrypted));
            Assert.DoesNotContain("test-key-not-for-production", encrypted);
        }

        client.DefaultRequestHeaders.Remove("X-Test-User");
        client.DefaultRequestHeaders.Add("X-Test-User", second.Id);
        var secondSettings = await client.GetFromJsonAsync<JsonElement>("/api/foundry-settings");
        Assert.False(secondSettings.GetProperty("hasApiKey").GetBoolean());

        client.DefaultRequestHeaders.Remove("X-Test-User");
        client.DefaultRequestHeaders.Add("X-Test-User", first.Id);
        token = await factory.GetAntiforgeryTokenAsync(client);
        using var update = new HttpRequestMessage(HttpMethod.Put, "/api/foundry-settings")
        {
            Content = JsonContent.Create(new
            {
                endpoint = "https://first.services.ai.azure.com",
                deploymentName = "updated",
                apiKey = (string?)null,
            }),
        };
        update.Headers.Add("X-CSRF-TOKEN", token);
        using var updated = await client.SendAsync(update);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var updatedSettings = await updated.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(updatedSettings.GetProperty("hasApiKey").GetBoolean());
        Assert.Equal("updated", updatedSettings.GetProperty("deploymentName").GetString());

        using var changeEndpoint = new HttpRequestMessage(HttpMethod.Put, "/api/foundry-settings")
        {
            Content = JsonContent.Create(new
            {
                endpoint = "https://other.services.ai.azure.com",
                deploymentName = "updated",
                apiKey = (string?)null,
            }),
        };
        changeEndpoint.Headers.Add("X-CSRF-TOKEN", token);
        using var rejected = await client.SendAsync(changeEndpoint);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
    }

    [Theory]
    [InlineData("http://first.services.ai.azure.com")]
    [InlineData("https://127.0.0.1")]
    [InlineData("https://first.services.ai.azure.com.evil.example")]
    [InlineData("https://first.services.ai.azure.com:8443")]
    [InlineData("https://first.services.ai.azure.com/path")]
    public async Task RejectsUnsafeEndpoints(string endpoint)
    {
        using var factory = new TestWebApplicationFactory();
        await factory.InitializeDatabaseAsync();
        var user = await factory.CreateUserAsync("user@example.test", "StrongPassword123!", "User");
        using var client = factory.CreateHttpsClient();
        client.DefaultRequestHeaders.Add("X-Test-User", user.Id);
        client.DefaultRequestHeaders.Add("X-Test-Role", "User");
        var token = await factory.GetAntiforgeryTokenAsync(client);
        using var request = new HttpRequestMessage(HttpMethod.Put, "/api/foundry-settings")
        {
            Content = JsonContent.Create(new { endpoint, deploymentName = "model", apiKey = "test-key" }),
        };
        request.Headers.Add("X-CSRF-TOKEN", token);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }
}
